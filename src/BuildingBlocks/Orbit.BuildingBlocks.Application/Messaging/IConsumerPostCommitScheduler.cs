namespace Orbit.BuildingBlocks.Application.Messaging;

/// <summary>
/// Schedules non-transactional side effects (such as cache invalidations) to execute only after
/// the consumer's database transaction commits, preventing concurrent readers from caching pre-commit state.
/// </summary>
public interface IConsumerPostCommitScheduler
{
    void Enqueue(Func<CancellationToken, Task> action);
}
