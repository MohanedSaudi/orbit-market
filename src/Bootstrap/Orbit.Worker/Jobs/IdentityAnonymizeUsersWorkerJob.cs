using Orbit.Modules.Identity.Infrastructure.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class IdentityAnonymizeUsersWorkerJob(AnonymizeUsersJob anonymizeUsersJob) : IOrbitJob
{
    public string JobName => AnonymizeUsersJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await anonymizeUsersJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
