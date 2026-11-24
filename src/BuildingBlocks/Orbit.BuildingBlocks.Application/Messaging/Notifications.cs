namespace Orbit.BuildingBlocks.Application.Messaging;

/// <summary>Something that happened. A notification may have zero or more handlers.</summary>
public interface INotification
{
}

public interface INotificationHandler<in TNotification>
    where TNotification : INotification
{
    Task HandleAsync(TNotification notification, CancellationToken cancellationToken);
}

public sealed record NotificationHandlerExecutor(
    object HandlerInstance,
    Func<INotification, CancellationToken, Task> HandlerCallback);

/// <summary>Strategy that decides how the handlers of one notification are executed.</summary>
public interface INotificationPublisher
{
    Task PublishAsync(
        IReadOnlyList<NotificationHandlerExecutor> handlerExecutors,
        INotification notification,
        CancellationToken cancellationToken);
}

/// <summary>Default: runs handlers one after another in registration order and stops at the first failure.</summary>
public sealed class SequentialNotificationPublisher : INotificationPublisher
{
    public async Task PublishAsync(
        IReadOnlyList<NotificationHandlerExecutor> handlerExecutors,
        INotification notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handlerExecutors);
        foreach (var executor in handlerExecutors)
        {
            await executor.HandlerCallback(notification, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>Runs every handler concurrently; all handlers run even if one fails.</summary>
public sealed class ParallelNotificationPublisher : INotificationPublisher
{
    public Task PublishAsync(
        IReadOnlyList<NotificationHandlerExecutor> handlerExecutors,
        INotification notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handlerExecutors);
        var tasks = new Task[handlerExecutors.Count];
        for (var i = 0; i < tasks.Length; i++)
        {
            tasks[i] = InvokeAsync(handlerExecutors[i], notification, cancellationToken);
        }

        return Task.WhenAll(tasks);
    }

    // Async wrapper turns synchronous handler exceptions into faulted tasks so remaining handlers still start.
    private static async Task InvokeAsync(
        NotificationHandlerExecutor executor,
        INotification notification,
        CancellationToken cancellationToken) =>
        await executor.HandlerCallback(notification, cancellationToken).ConfigureAwait(false);
}
