using Orbit.Modules.Ordering.Infrastructure.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class OrderingExpireCartsWorkerJob(ExpireCartsJob expireCartsJob) : IOrbitJob
{
    public string JobName => ExpireCartsJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await expireCartsJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
