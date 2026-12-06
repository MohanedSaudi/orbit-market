using Orbit.Modules.Payments.Infrastructure.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class PaymentsReconciliationWorkerJob(ReconciliationJob reconciliationJob) : IOrbitJob
{
    public string JobName => ReconciliationJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await reconciliationJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
