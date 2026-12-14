using Orbit.Modules.Vendors.Infrastructure.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class VendorsRecalculateTiersWorkerJob(RecalculateTiersJob recalculateTiersJob) : IOrbitJob
{
    public string JobName => RecalculateTiersJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await recalculateTiersJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
