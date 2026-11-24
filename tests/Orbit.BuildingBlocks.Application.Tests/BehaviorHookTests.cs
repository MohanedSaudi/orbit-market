using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Exceptions;
using Orbit.BuildingBlocks.Application.Tracing;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Tests;

public sealed class BehaviorHookTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Unhandled_exception_becomes_failure_result_rolls_back_and_releases_idempotency_key()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(Widgets.Valid("boom"), Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(ExceptionHandlingErrors.Unexpected, result.Error);
        Assert.Equal(ErrorType.Failure, result.Error.Type);
        Assert.Equal(
            ["Logging", "Authorization", "Validation", "Idempotency", "Transaction", "Handler", "Rollback", "IdempotencyRelease"],
            provider.Log().Entries);
        var faulted = Assert.Single(provider.Logs().Entries, entry => entry.EventId.Name == "RequestFaulted");
        Assert.Equal(LogLevel.Error, faulted.Level);
        Assert.IsType<InvalidOperationException>(faulted.Exception);
    }

    [Fact]
    public async Task Registered_exception_mapper_translates_concurrency_faults_to_conflict()
    {
        await using var provider = TestHost.Create(services =>
            services.AddSingleton<IExceptionErrorMapper, ConcurrencyExceptionMapper>());
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(Widgets.Valid("race"), Ct);

        Assert.Equal(ErrorType.Conflict, result.Error.Type);
        Assert.Equal("General.Concurrency", result.Error.Code);
    }

    [Fact]
    public async Task Unmapped_exception_falls_back_to_unexpected_failure()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(Widgets.Valid("race"), Ct);

        Assert.Equal(ExceptionHandlingErrors.Unexpected, result.Error);
    }

    [Fact]
    public async Task Cancellation_is_propagated_not_converted()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Dispatcher().SendAsync(Widgets.Valid(), cts.Token));
    }

    [Fact]
    public async Task Commit_failure_is_converted_by_exception_handling()
    {
        await using var provider = TestHost.Create();
        provider.GetRequiredService<FakeUnitOfWork>().FailOnCommit = true;
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(Widgets.Valid(), Ct);

        Assert.Equal(ExceptionHandlingErrors.Unexpected, result.Error);
        Assert.Contains("Rollback", provider.Log().Entries);
    }

    [Fact]
    public async Task Authorization_failure_short_circuits_before_validation()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(Widgets.Valid("deny"), Ct);

        Assert.Equal(ErrorType.Forbidden, result.Error.Type);
        Assert.Equal(["Logging", "Authorization"], provider.Log().Entries);
    }

    [Fact]
    public async Task Query_authorization_failure_returns_unauthorized()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(new GetWidget(-1), Ct);

        Assert.Equal(ErrorType.Unauthorized, result.Error.Type);
        Assert.Equal(["Authorization"], provider.Log().Entries);
    }

    [Fact]
    public async Task Business_failure_is_not_committed_but_is_recorded_for_idempotent_replay()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(Widgets.Valid("missing"), Ct);

        Assert.Equal(ErrorType.NotFound, result.Error.Type);
        Assert.Equal(
            ["Logging", "Authorization", "Validation", "Idempotency", "Transaction", "Handler", "Rollback", "IdempotencyComplete"],
            provider.Log().Entries);
    }

    [Fact]
    public async Task Completed_idempotency_key_replays_the_stored_response_without_running_the_handler()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();
        var dispatcher = scope.Dispatcher();

        var first = await dispatcher.SendAsync(Widgets.Valid(key: "same"), Ct);
        var replay = await dispatcher.SendAsync(Widgets.Valid(key: "same"), Ct);

        Assert.Same(first, replay);
        Assert.Single(provider.Log().Entries, entry => entry == "Handler");
        Assert.Equal(1, provider.GetRequiredService<FakeUnitOfWork>().Commits);
    }

    [Fact]
    public async Task Rejected_idempotency_key_returns_the_store_error()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(Widgets.Valid(key: "in-progress"), Ct);

        Assert.Equal("Idempotency.InProgress", result.Error.Code);
        Assert.DoesNotContain("Handler", provider.Log().Entries);
    }

    [Fact]
    public async Task Failed_query_results_are_not_cached()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();
        var dispatcher = scope.Dispatcher();

        await dispatcher.SendAsync(new GetWidget(404), Ct);
        var second = await dispatcher.SendAsync(new GetWidget(404), Ct);

        Assert.Equal(ErrorType.NotFound, second.Error.Type);
        Assert.Equal(2, provider.Log().Entries.Count(entry => entry == "Handler"));
        Assert.DoesNotContain("CacheSet", provider.Log().Entries);
    }

    [Fact]
    public async Task Tracing_records_request_kind_and_error_details()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();
        using var trace = new TraceCapture();

        await scope.Dispatcher().SendAsync(Widgets.Valid("missing"), Ct);
        await scope.Dispatcher().SendAsync(new GetWidget(1), Ct);

        var command = Assert.Single(trace.Activities, activity => activity.DisplayName == nameof(CreateWidget));
        Assert.Equal("command", command.GetTagItem("orbit.request.kind"));
        Assert.Equal(ActivityStatusCode.Error, command.Status);
        Assert.Equal("Widget.NotFound", command.GetTagItem("orbit.error.code"));
        Assert.Equal(nameof(ErrorType.NotFound), command.GetTagItem("orbit.error.type"));

        var query = Assert.Single(trace.Activities, activity => activity.DisplayName == nameof(GetWidget));
        Assert.Equal("query", query.GetTagItem("orbit.request.kind"));
        Assert.Equal(ActivityStatusCode.Ok, query.Status);
    }

    [Fact]
    public async Task Tracing_marks_cancelled_requests_as_errors()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();
        using var trace = new TraceCapture();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Dispatcher().SendAsync(Widgets.Valid(), cts.Token));

        Assert.Equal(ActivityStatusCode.Error, Assert.Single(trace.Activities).Status);
    }

    [Fact]
    public async Task Logging_writes_structured_command_properties_using_time_provider()
    {
        await using var provider = TestHost.Create(services =>
            services.AddSingleton<TimeProvider>(new SteppingTimeProvider(TimeSpan.FromMilliseconds(250))));
        await using var scope = provider.CreateAsyncScope();

        await scope.Dispatcher().SendAsync(Widgets.Valid(), Ct);
        await scope.Dispatcher().SendAsync(Widgets.Valid("missing", "key-2"), Ct);

        var handled = Assert.Single(provider.Logs().Entries, entry => entry.EventId.Name == "CommandHandled");
        Assert.Equal(LogLevel.Information, handled.Level);
        Assert.Equal(nameof(CreateWidget), handled.State["CommandName"]);
        Assert.Equal(250d, handled.State["ElapsedMilliseconds"]);

        var failed = Assert.Single(provider.Logs().Entries, entry => entry.EventId.Name == "CommandFailed");
        Assert.Equal(LogLevel.Warning, failed.Level);
        Assert.Equal("Widget.NotFound", failed.State["ErrorCode"]);
        Assert.Equal(ErrorType.NotFound, failed.State["ErrorType"]);
    }

    [Fact]
    public async Task Queries_are_not_logged_by_the_logging_behavior()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        await scope.Dispatcher().SendAsync(new GetWidget(3), Ct);

        Assert.DoesNotContain(provider.Logs().Entries, entry => entry.EventId.Name is "CommandHandling" or "CommandHandled");
    }

    [Fact]
    public async Task Request_duration_metric_is_recorded_with_outcome()
    {
        await using var provider = TestHost.Create();
        var meterFactory = provider.GetRequiredService<IMeterFactory>();
        var measurements = new List<(double Value, Dictionary<string, object?> Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == DispatcherTelemetry.MeterName && ReferenceEquals(instrument.Meter.Scope, meterFactory))
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
        {
            var dictionary = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var tag in tags)
            {
                dictionary[tag.Key] = tag.Value;
            }

            lock (measurements)
            {
                measurements.Add((value, dictionary));
            }
        });
        listener.Start();
        await using var scope = provider.CreateAsyncScope();

        await scope.Dispatcher().SendAsync(new GetWidget(404), Ct);

        var measurement = Assert.Single(measurements);
        Assert.True(measurement.Value >= 0);
        Assert.Equal(nameof(GetWidget), measurement.Tags["orbit.request.name"]);
        Assert.Equal("failure", measurement.Tags["orbit.request.outcome"]);
        Assert.Equal("Widget.NotFound", measurement.Tags["orbit.error.code"]);
    }
}
