using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Consumer;

public sealed class ConsumerPostCommitSchedulerTests
{
    [Fact]
    public async Task FlushAsync_ExecutesCallbacksInOrder_AndContinuesAfterNonFatalFailure()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ConsumerPostCommitScheduler scheduler = new();
        List<int> executed = [];

        scheduler.Enqueue(ctArg =>
        {
            executed.Add(1);
            return Task.CompletedTask;
        });
        scheduler.Enqueue(_ => throw new InvalidOperationException("Transient Redis timeout"));
        scheduler.Enqueue(ctArg =>
        {
            executed.Add(3);
            return Task.CompletedTask;
        });

        await scheduler.FlushAsync(NullLogger.Instance, Guid.CreateVersion7(), ct);

        Assert.Equal([1, 3], executed);

        // FlushAsync drains the queue so a second flush is a no-op.
        await scheduler.FlushAsync(NullLogger.Instance, Guid.CreateVersion7(), ct);
        Assert.Equal([1, 3], executed);
    }

    [Fact]
    public async Task Clear_DiscardsQueuedCallbacks_WithoutExecutingThem()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ConsumerPostCommitScheduler scheduler = new();
        bool called = false;

        scheduler.Enqueue(_ =>
        {
            called = true;
            return Task.CompletedTask;
        });

        scheduler.Clear();
        await scheduler.FlushAsync(NullLogger.Instance, Guid.CreateVersion7(), ct);

        Assert.False(called);
    }
}
