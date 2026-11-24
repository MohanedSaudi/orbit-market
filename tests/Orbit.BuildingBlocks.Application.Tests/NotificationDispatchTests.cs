using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.BuildingBlocks.Application.Tests;

public sealed class NotificationDispatchTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_handlers_execute_in_registration_order_with_the_cancellation_token()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        await scope.Dispatcher().PublishAsync(new WidgetCreated("w1"), cts.Token);

        Assert.Equal(["Audit:w1", "Email:w1"], provider.Log().Entries);
        Assert.Equal([cts.Token, cts.Token], provider.Log().Tokens);
    }

    [Fact]
    public async Task Notification_published_through_its_interface_reaches_concrete_handlers()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();
        INotification notification = new WidgetCreated("w2");

        await scope.Dispatcher().PublishAsync(notification, Ct);

        Assert.Equal(["Audit:w2", "Email:w2"], provider.Log().Entries);
    }

    [Fact]
    public async Task Untyped_publish_reaches_handlers()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        await scope.Dispatcher().PublishAsync((object)new WidgetCreated("w3"), Ct);

        Assert.Equal(["Audit:w3", "Email:w3"], provider.Log().Entries);
    }

    [Fact]
    public async Task Untyped_publish_rejects_objects_that_are_not_notifications()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        await Assert.ThrowsAsync<ArgumentException>(() => scope.Dispatcher().PublishAsync(new object(), Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => scope.Dispatcher().PublishAsync((object)null!, Ct));
    }

    [Fact]
    public async Task Notification_without_handlers_completes()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        await scope.Dispatcher().PublishAsync(new NobodyListens(), Ct);

        Assert.Empty(provider.Log().Entries);
    }

    [Fact]
    public async Task Sequential_publisher_stops_at_the_first_failing_handler()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.Dispatcher().PublishAsync(new FaultyNotification(), Ct));

        Assert.Equal(["Throwing"], provider.Log().Entries);
    }

    [Fact]
    public async Task Parallel_publisher_runs_every_handler()
    {
        await using var provider = TestHost.Create(configureDispatcher: options => options.UseParallelNotificationPublisher());
        await using var scope = provider.CreateAsyncScope();

        await scope.Dispatcher().PublishAsync(new WidgetCreated("p"), Ct);

        Assert.Equal(["Audit:p", "Email:p"], provider.Log().Entries.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Parallel_publisher_runs_remaining_handlers_when_one_fails()
    {
        await using var provider = TestHost.Create(configureDispatcher: options => options.UseParallelNotificationPublisher());
        await using var scope = provider.CreateAsyncScope();

        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.Dispatcher().PublishAsync(new FaultyNotification(), Ct));

        Assert.Equal(["Second", "Throwing"], provider.Log().Entries.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Publish_is_traced()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();
        using var trace = new TraceCapture();

        await scope.Dispatcher().PublishAsync(new WidgetCreated("t"), Ct);

        var activity = Assert.Single(trace.Activities);
        Assert.Equal(nameof(WidgetCreated), activity.DisplayName);
        Assert.Equal("notification", activity.GetTagItem("orbit.request.kind"));
    }
}
