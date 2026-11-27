using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging.Abstractions;

using Orbit.Worker.Jobs;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Jobs;

public sealed class OrbitJobRunnerTests
{
    [Fact]
    public async Task RunAsync_PropagatesW3CTraceParent_AndCreatesActivityUnderOrbitJobsSource()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        List<Activity> capturedActivities = [];
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == JobTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => capturedActivities.Add(activity)
        };
        ActivitySource.AddActivityListener(listener);

        using var parent = new Activity("enqueue-parent");
        parent.SetIdFormat(ActivityIdFormat.W3C);
        parent.Start();
        string parentTraceId = parent.TraceId.ToHexString();
        string parentSpanId = parent.SpanId.ToHexString();
        string parentTraceParent = parent.Id!;
        parent.Stop();

        var store = new InMemoryJobIdempotencyStore();
        var timeProvider = new TestTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var runner = new OrbitJobRunner(store, timeProvider, NullLogger<OrbitJobRunner>.Instance);

        string? observedTraceParent = null;
        var job = new DelegateJob("sample-job", (ctx, _) =>
        {
            observedTraceParent = Activity.Current?.Id;
            return Task.CompletedTask;
        });

        OrbitJobRunResult result = await runner.RunAsync(
            job,
            executionId: "exec-1",
            traceParent: parentTraceParent,
            traceState: "orbit=1",
            cancellationToken: ct);

        Assert.Equal(OrbitJobRunOutcome.Succeeded, result.Outcome);
        Assert.Equal(parentTraceId, result.TraceId);
        Assert.NotNull(observedTraceParent);

        Activity jobActivity = Assert.Single(capturedActivities);
        Assert.Equal(ActivityKind.Internal, jobActivity.Kind);
        Assert.Equal(parentTraceId, jobActivity.TraceId.ToHexString());
        Assert.Equal(parentSpanId, jobActivity.ParentSpanId.ToHexString());
        Assert.Equal("sample-job", jobActivity.GetTagItem("orbit.job.name"));
        Assert.Equal("exec-1", jobActivity.GetTagItem("orbit.job.execution_id"));
    }

    [Fact]
    public async Task RunAsync_RecordsExecutedAndDurationMetrics()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        long executedCount = 0;
        double? recordedDuration = null;

        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == JobTelemetry.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            if (instrument.Name == JobTelemetry.JobsExecutedCounterName && HasTag(tags, "orbit.job.name", "metrics-job"))
            {
                Interlocked.Add(ref executedCount, measurement);
            }
        });
        meterListener.SetMeasurementEventCallback<double>((instrument, measurement, tags, _) =>
        {
            if (instrument.Name == JobTelemetry.JobDurationHistogramName && HasTag(tags, "orbit.job.name", "metrics-job"))
            {
                recordedDuration = measurement;
            }
        });
        meterListener.Start();

        var runner = new OrbitJobRunner(
            new InMemoryJobIdempotencyStore(),
            TimeProvider.System,
            NullLogger<OrbitJobRunner>.Instance);
        var job = new DelegateJob("metrics-job", (_, _) => Task.CompletedTask);

        OrbitJobRunResult result = await runner.RunAsync(job, executionId: "exec-metrics", cancellationToken: ct);

        Assert.Equal(OrbitJobRunOutcome.Succeeded, result.Outcome);
        Assert.Equal(1, Interlocked.Read(ref executedCount));
        Assert.NotNull(recordedDuration);
        Assert.True(recordedDuration >= 0);
    }

    [Fact]
    public async Task RunAsync_WhenSameExecutionIdRunTwice_SkipsDuplicateIdempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var runner = new OrbitJobRunner(
            new InMemoryJobIdempotencyStore(),
            TimeProvider.System,
            NullLogger<OrbitJobRunner>.Instance);

        int invocationCount = 0;
        var job = new DelegateJob("idempotent-job", (_, _) =>
        {
            invocationCount++;
            return Task.CompletedTask;
        });

        OrbitJobRunResult first = await runner.RunAsync(job, executionId: "dup-42", cancellationToken: ct);
        OrbitJobRunResult second = await runner.RunAsync(job, executionId: "dup-42", cancellationToken: ct);

        Assert.Equal(OrbitJobRunOutcome.Succeeded, first.Outcome);
        Assert.Equal(OrbitJobRunOutcome.SkippedDuplicate, second.Outcome);
        Assert.Equal(1, invocationCount);
    }

    [Fact]
    public async Task RunAsync_WhenRetryableFailureOccurs_ReleasesClaimAndRecordsFailureMetric_AllowingRetry()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        long failedCount = 0;

        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == JobTelemetry.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            if (instrument.Name == JobTelemetry.JobsFailedCounterName && HasTag(tags, "orbit.job.name", "retry-job"))
            {
                Interlocked.Add(ref failedCount, measurement);
            }
        });
        meterListener.Start();

        var runner = new OrbitJobRunner(
            new InMemoryJobIdempotencyStore(),
            TimeProvider.System,
            NullLogger<OrbitJobRunner>.Instance);

        int attempts = 0;
        var job = new DelegateJob("retry-job", (_, _) =>
        {
            attempts++;
            if (attempts == 1)
            {
                throw new TimeoutException("Transient DB timeout.");
            }

            return Task.CompletedTask;
        });

        await Assert.ThrowsAsync<TimeoutException>(() =>
            runner.RunAsync(job, executionId: "retry-1", cancellationToken: ct));

        OrbitJobRunResult retryResult = await runner.RunAsync(job, executionId: "retry-1", cancellationToken: ct);

        Assert.Equal(OrbitJobRunOutcome.Succeeded, retryResult.Outcome);
        Assert.Equal(2, attempts);
        Assert.Equal(1, Interlocked.Read(ref failedCount));
    }

    [Fact]
    public async Task RunAsync_WhenNonRetryableFailureOccurs_MarksTerminalFailureAndDoesNotRethrow()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var runner = new OrbitJobRunner(
            new InMemoryJobIdempotencyStore(),
            TimeProvider.System,
            NullLogger<OrbitJobRunner>.Instance);

        int invocations = 0;
        var job = new DelegateJob("non-retry-job", (_, _) =>
        {
            invocations++;
            throw new NonRetryableJobException("Corrupt job payload.");
        });

        OrbitJobRunResult first = await runner.RunAsync(job, executionId: "perm-1", cancellationToken: ct);
        OrbitJobRunResult second = await runner.RunAsync(job, executionId: "perm-1", cancellationToken: ct);

        Assert.Equal(OrbitJobRunOutcome.FailedNonRetryable, first.Outcome);
        Assert.Equal(OrbitJobRunOutcome.SkippedDuplicate, second.Outcome);
        Assert.Equal(1, invocations);
    }

    [Fact]
    public async Task RunAsync_WhenCancelled_PropagatesOperationCanceledExceptionAndReleasesClaim()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var runner = new OrbitJobRunner(
            new InMemoryJobIdempotencyStore(),
            TimeProvider.System,
            NullLogger<OrbitJobRunner>.Instance);

        int invocations = 0;
        var job = new DelegateJob("cancel-job", (_, token) =>
        {
            invocations++;
            if (invocations == 1)
            {
                cts.Cancel();
                token.ThrowIfCancellationRequested();
            }

            return Task.CompletedTask;
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            runner.RunAsync(job, executionId: "cancel-1", cancellationToken: cts.Token));

        OrbitJobRunResult retry = await runner.RunAsync(job, executionId: "cancel-1", cancellationToken: ct);
        Assert.Equal(OrbitJobRunOutcome.Succeeded, retry.Outcome);
        Assert.Equal(2, invocations);
    }

    private static bool HasTag(ReadOnlySpan<KeyValuePair<string, object?>> tags, string key, string expected)
    {
        foreach (KeyValuePair<string, object?> tag in tags)
        {
            if (tag.Key == key && string.Equals(tag.Value?.ToString(), expected, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class DelegateJob(string jobName, Func<OrbitJobContext, CancellationToken, Task> handler) : IOrbitJob
    {
        public string JobName { get; } = jobName;

        public Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken) =>
            handler(context, cancellationToken);
    }
}
