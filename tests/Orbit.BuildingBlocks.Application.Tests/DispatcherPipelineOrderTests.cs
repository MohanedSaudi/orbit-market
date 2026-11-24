using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Authorization;
using Orbit.BuildingBlocks.Application.Caching;
using Orbit.BuildingBlocks.Application.Exceptions;
using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Logging;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Tracing;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Application.Validation;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Tests;

public sealed class DispatcherPipelineOrderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Idempotent_command_pipeline_resolves_behaviors_in_mandated_order()
    {
        Type[] expected =
        [
            typeof(TracingBehavior<,>),
            typeof(LoggingBehavior<,>),
            typeof(ExceptionHandlingBehavior<,>),
            typeof(AuthorizationBehavior<,>),
            typeof(ValidationBehavior<,>),
            typeof(IdempotencyBehavior<,>),
            typeof(UnitOfWorkBehavior<,>)
        ];

        Assert.Equal(expected, ResolveBehaviorTypes<CreateWidget, Result<Guid>>());
    }

    [Fact]
    public void Plain_command_pipeline_skips_idempotency_hook()
    {
        Type[] expected =
        [
            typeof(TracingBehavior<,>),
            typeof(LoggingBehavior<,>),
            typeof(ExceptionHandlingBehavior<,>),
            typeof(AuthorizationBehavior<,>),
            typeof(ValidationBehavior<,>),
            typeof(UnitOfWorkBehavior<,>)
        ];

        Assert.Equal(expected, ResolveBehaviorTypes<ArchiveWidget, Result>());
    }

    [Fact]
    public void Cacheable_query_pipeline_resolves_behaviors_in_mandated_order()
    {
        Type[] expected =
        [
            typeof(TracingBehavior<,>),
            typeof(ExceptionHandlingBehavior<,>),
            typeof(AuthorizationBehavior<,>),
            typeof(ValidationBehavior<,>),
            typeof(CachingBehavior<,>)
        ];

        Assert.Equal(expected, ResolveBehaviorTypes<GetWidget, Result<string>>());
    }

    [Fact]
    public void Plain_query_pipeline_has_no_logging_transaction_or_caching()
    {
        Type[] expected =
        [
            typeof(TracingBehavior<,>),
            typeof(ExceptionHandlingBehavior<,>),
            typeof(AuthorizationBehavior<,>),
            typeof(ValidationBehavior<,>)
        ];

        Assert.Equal(expected, ResolveBehaviorTypes<OrphanQuery, Result<int>>());
    }

    [Fact]
    public async Task Command_dispatch_invokes_every_stage_in_exact_sequence()
    {
        await using var provider = TestHost.Create();
        var log = provider.Log();
        using var trace = new TraceCapture(_ => log.Add("Tracing"));
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(Widgets.Valid(), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(Widgets.Id, result.Value);
        Assert.Equal(
            ["Tracing", "Logging", "Authorization", "Validation", "Idempotency", "Transaction", "Handler", "Commit", "IdempotencyComplete"],
            log.Entries);
    }

    [Fact]
    public async Task Query_dispatch_invokes_every_stage_in_exact_sequence_and_serves_cache_hits()
    {
        await using var provider = TestHost.Create();
        var log = provider.Log();
        using var trace = new TraceCapture(_ => log.Add("Tracing"));
        await using var scope = provider.CreateAsyncScope();
        var dispatcher = scope.Dispatcher();

        var first = await dispatcher.SendAsync(new GetWidget(7), Ct);
        var second = await dispatcher.SendAsync(new GetWidget(7), Ct);

        Assert.Equal("widget-7", first.Value);
        Assert.Equal("widget-7", second.Value);
        Assert.Equal(
            [
                "Tracing", "Authorization", "Validation", "Caching", "Handler", "CacheSet",
                "Tracing", "Authorization", "Validation", "Caching"
            ],
            log.Entries);
    }

    [Fact]
    public async Task Custom_open_behaviors_run_after_built_in_behaviors_and_before_the_handler()
    {
        await using var provider = TestHost.Create(
            configureDispatcher: options => options.AddOpenBehavior(typeof(RecordingBehavior<,>)));
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(new ArchiveWidget(Widgets.Id), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(["Logging", "Transaction", "Custom", "Handler", "Commit"], provider.Log().Entries);
    }

    private static Type[] ResolveBehaviorTypes<TRequest, TResponse>()
        where TRequest : IRequest<TResponse>
        where TResponse : Result
    {
        using var provider = TestHost.Create();
        using var scope = provider.CreateScope();
        return
        [
            .. scope.ServiceProvider
                .GetServices<IPipelineBehavior<TRequest, TResponse>>()
                .Select(behavior => behavior.GetType().GetGenericTypeDefinition())
        ];
    }
}
