using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

internal sealed class ConsumerPostCommitScheduler : IConsumerPostCommitScheduler
{
    private readonly List<Func<CancellationToken, Task>> _actions = [];

    public void Enqueue(Func<CancellationToken, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _actions.Add(action);
    }

    public async Task FlushAsync(ILogger logger, Guid eventId, CancellationToken cancellationToken)
    {
        if (_actions.Count == 0)
        {
            return;
        }

        Func<CancellationToken, Task>[] snapshot = [.. _actions];
        _actions.Clear();

        foreach (Func<CancellationToken, Task> action in snapshot)
        {
            try
            {
                await action(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // DB commit already succeeded; log and continue so one transient post-commit failure
                // does not block remaining callbacks or trigger ambiguous-commit recovery.
                ConsumerLog.PostCommitActionFailed(logger, ex, eventId);
            }
        }
    }

    public void Clear() => _actions.Clear();
}
