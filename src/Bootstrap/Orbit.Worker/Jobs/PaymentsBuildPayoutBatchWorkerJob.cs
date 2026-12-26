using Orbit.Modules.Payments.Infrastructure.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class PaymentsBuildPayoutBatchWorkerJob(BuildPayoutBatchJob buildPayoutBatchJob) : IOrbitJob
{
    public string JobName => BuildPayoutBatchJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await buildPayoutBatchJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
