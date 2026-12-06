using Hangfire;

using Orbit.Modules.Notifications;
using Orbit.Modules.Notifications.Jobs;

namespace Orbit.Worker.Jobs;

internal sealed class NotificationsRetryFailedWorkerJob(RetryFailedNotificationsJob retryJob) : IOrbitJob
{
    public string JobName => RetryFailedNotificationsJob.JobId;

    public async Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await retryJob.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class HangfireNotificationRetryScheduler(IBackgroundJobClient backgroundJobClient) : INotificationRetryScheduler
{
    public Task ScheduleRetryAsync(NotificationRequestId requestId, DateTimeOffset runAtUtc, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Guid id = requestId.Value;
        backgroundJobClient.Schedule<RetryFailedNotificationsJob>(
            job => job.RetrySingleAsync(id, CancellationToken.None),
            runAtUtc);
        return Task.CompletedTask;
    }
}
