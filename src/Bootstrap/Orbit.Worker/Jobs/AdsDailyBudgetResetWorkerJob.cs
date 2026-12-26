using Orbit.Modules.Ads.Infrastructure.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class AdsDailyBudgetResetWorkerJob(DailyBudgetResetJob dailyBudgetResetJob) : IOrbitJob
{
    public string JobName => DailyBudgetResetJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await dailyBudgetResetJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
