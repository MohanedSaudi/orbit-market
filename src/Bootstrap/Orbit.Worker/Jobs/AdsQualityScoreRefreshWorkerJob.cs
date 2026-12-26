using Orbit.Modules.Ads.Infrastructure.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class AdsQualityScoreRefreshWorkerJob(QualityScoreRefreshJob qualityScoreRefreshJob) : IOrbitJob
{
    public string JobName => QualityScoreRefreshJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await qualityScoreRefreshJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
