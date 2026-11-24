using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Exceptions;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Tests;

public sealed class DispatcherTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Non_generic_command_returns_result()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(new ArchiveWidget(Widgets.Id), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, provider.GetRequiredService<FakeUnitOfWork>().Commits);
    }

    [Fact]
    public async Task Untyped_send_dispatches_by_runtime_type()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync((object)Widgets.Valid(), Ct);

        Assert.Equal(Widgets.Id, Assert.IsType<Result<Guid>>(result).Value);
    }

    [Fact]
    public async Task Untyped_send_rejects_objects_that_are_not_requests()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        await Assert.ThrowsAsync<ArgumentException>(() => scope.Dispatcher().SendAsync(new object(), Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => scope.Dispatcher().SendAsync((object)null!, Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => scope.Dispatcher().SendAsync((CreateWidget)null!, Ct));
    }

    [Fact]
    public async Task Stream_query_runs_the_query_pipeline_and_streams_items()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(new StreamWidgets(3), Ct);

        Assert.True(result.IsSuccess);
        var items = await result.Value.ToArrayAsync(Ct);
        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task Missing_handler_is_reported_as_logged_fault()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(new OrphanQuery(), Ct);

        Assert.Equal(ExceptionHandlingErrors.Unexpected, result.Error);
        var fault = Assert.Single(provider.Logs().Entries, entry => entry.EventId.Name == "RequestFaulted");
        Assert.Contains(nameof(OrphanQuery), fault.Exception!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Registering_twice_does_not_duplicate_handlers_or_behaviors()
    {
        await using var provider = TestHost.Create(services =>
            services.AddOrbitDispatcher(options => options.RegisterServicesFromAssemblyContaining<CreateWidget>()));
        await using var scope = provider.CreateAsyncScope();

        await scope.Dispatcher().PublishAsync(new WidgetCreated("once"), Ct);
        await scope.Dispatcher().SendAsync(new ArchiveWidget(Widgets.Id), Ct);

        Assert.Equal(["Audit:once", "Email:once", "Logging", "Transaction", "Handler", "Commit"], provider.Log().Entries);
    }

    [Fact]
    public void Conflicting_request_handler_registration_is_rejected()
    {
        var services = new ServiceCollection();
        services.AddTransient<IRequestHandler<CreateWidget, Result<Guid>>>(_ => throw new NotSupportedException());

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddOrbitDispatcher(options => options.RegisterServicesFromAssemblyContaining<CreateWidget>()));
        Assert.Contains(nameof(CreateWidget), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Options_reject_invalid_arguments()
    {
        var options = new DispatcherOptions();

        Assert.Throws<ArgumentNullException>(() => options.RegisterServicesFromAssembly(null!));
        Assert.Throws<ArgumentException>(() => options.AddOpenBehavior(typeof(RecordingBehavior<ArchiveWidget, Result>)));
        Assert.Throws<ArgumentException>(() => options.AddOpenBehavior(typeof(List<>)));
        Assert.Throws<ArgumentException>(() => options.UseNotificationPublisher(typeof(string)));
    }

    [Fact]
    public async Task Custom_notification_publisher_type_is_used()
    {
        await using var provider = TestHost.Create(
            configureDispatcher: options => options.UseNotificationPublisher(typeof(ParallelNotificationPublisher)));

        Assert.IsType<ParallelNotificationPublisher>(provider.GetRequiredService<INotificationPublisher>());
    }

    [Fact]
    public void Add_dispatcher_rejects_null_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => DispatcherServiceCollectionExtensions.AddOrbitDispatcher(null!, _ => { }));
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddOrbitDispatcher(null!));
    }
}
