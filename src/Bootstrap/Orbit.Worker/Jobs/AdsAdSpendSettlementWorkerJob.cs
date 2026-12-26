using Orbit.Modules.Ads.Infrastructure.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class AdsAdSpendSettlementWorkerJob(AdSpendSettlementJob adSpendSettlementJob) : IOrbitJob
{
    public string JobName => AdSpendSettlementJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await adSpendSettlementJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
