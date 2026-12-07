using Orbit.Modules.Pricing.Infrastructure.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class PricingExpirePromotionsWorkerJob(ExpirePromotionsJob expirePromotionsJob) : IOrbitJob
{
    public string JobName => ExpirePromotionsJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await expirePromotionsJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
