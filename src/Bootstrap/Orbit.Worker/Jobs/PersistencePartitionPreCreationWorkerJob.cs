using Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;

namespace Orbit.Worker.Jobs;

internal sealed class PersistencePartitionPreCreationWorkerJob(PartitionPreCreationJob partitionPreCreationJob) : IOrbitJob
{
    public string JobName => PartitionPreCreationJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await partitionPreCreationJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
