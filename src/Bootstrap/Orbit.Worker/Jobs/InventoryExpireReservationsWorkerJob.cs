using Orbit.Modules.Inventory.Infrastructure.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class InventoryExpireReservationsWorkerJob(ExpireReservationsJob expireReservationsJob) : IOrbitJob
{
    public string JobName => ExpireReservationsJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await expireReservationsJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
