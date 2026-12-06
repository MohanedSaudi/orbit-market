using Orbit.Modules.Ordering.Infrastructure.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class OrderingCloseReturnWindowsWorkerJob(CloseReturnWindowsJob closeReturnWindowsJob) : IOrbitJob
{
    public string JobName => CloseReturnWindowsJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await closeReturnWindowsJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
