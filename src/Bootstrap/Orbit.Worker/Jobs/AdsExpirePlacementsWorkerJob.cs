using Orbit.Modules.Ads.Infrastructure.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class AdsExpirePlacementsWorkerJob(ExpirePlacementsJob expirePlacementsJob) : IOrbitJob
{
    public string JobName => ExpirePlacementsJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await expirePlacementsJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
