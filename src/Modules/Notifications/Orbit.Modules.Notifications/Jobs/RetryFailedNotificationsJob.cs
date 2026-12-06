using System.Diagnostics;

using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.Modules.Notifications.Channels;
using Orbit.Modules.Notifications.Persistence;

namespace Orbit.Modules.Notifications.Jobs;

public sealed class NotificationRetryOptions
{
    public const string SectionName = "Notifications:Retry";

    public const string DefaultCronExpression = "*/1 * * * *";

    public int BatchSize { get; init; } = 50;

    public int MaxBatchesPerRun { get; init; } = 20;

    public int MaxAttempts { get; init; } = 5;

    public IReadOnlyList<int> BackoffDelaysSeconds { get; init; } = [30, 120, 600, 1800, 7200];

    public string CronExpression { get; init; } = DefaultCronExpression;

    public IReadOnlyList<TimeSpan> GetBackoffSchedule() =>
        [.. BackoffDelaysSeconds.Select(seconds => TimeSpan.FromSeconds(seconds))];

    public void Validate()
    {
        if (BatchSize is < 1 or > 500)
        {
            throw new ArgumentOutOfRangeException(nameof(BatchSize), "BatchSize must be between 1 and 500.");
        }

        if (MaxBatchesPerRun is < 1 or > 200)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxBatchesPerRun), "MaxBatchesPerRun must be between 1 and 200.");
        }

        if (MaxAttempts is < 1 or > 20)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxAttempts), "MaxAttempts must be between 1 and 20.");
        }

        if (BackoffDelaysSeconds is null || BackoffDelaysSeconds.Count == 0 || BackoffDelaysSeconds.Any(s => s <= 0))
        {
            throw new ArgumentException("BackoffDelaysSeconds must contain positive delays.", nameof(BackoffDelaysSeconds));
        }

        if (string.IsNullOrWhiteSpace(CronExpression))
        {
            throw new ArgumentException("CronExpression is required.", nameof(CronExpression));
        }
    }
}

public sealed record RetryFailedNotificationsJobResult(
    int ProcessedCount,
    int SentCount,
    int RescheduledCount,
    int PermanentlyFailedCount);

/// <summary>
/// Hangfire-schedulable job that retries transiently failed email notifications using exponential backoff
/// and <c>FOR UPDATE SKIP LOCKED</c> batch claiming.
/// </summary>
public sealed class RetryFailedNotificationsJob
{
    public const string JobId = "notifications-retry-failed";

    public const string DefaultCronExpression = NotificationRetryOptions.DefaultCronExpression;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly NotificationRetryOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RetryFailedNotificationsJob> _logger;

    public RetryFailedNotificationsJob(
        IServiceScopeFactory scopeFactory,
        IOptions<NotificationRetryOptions> options,
        TimeProvider timeProvider,
        ILogger<RetryFailedNotificationsJob> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        NotificationRetryOptions cfg = options.Value;
        cfg.Validate();

        _scopeFactory = scopeFactory;
        _options = cfg;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<RetryFailedNotificationsJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        using Activity? activity = NotificationsTelemetry.ActivitySource.StartActivity("notifications.jobs.retry_failed");
        activity?.SetTag("orbit.job.name", JobId);

        int processed = 0;
        int sent = 0;
        int rescheduled = 0;
        int permanentlyFailed = 0;
        IReadOnlyList<TimeSpan> backoff = _options.GetBackoffSchedule();

        for (int batch = 0; batch < _options.MaxBatchesPerRun; batch++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            INotificationInboxStore store = scope.ServiceProvider.GetRequiredService<INotificationInboxStore>();
            IEmailSender emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
            INotificationRetryScheduler scheduler = scope.ServiceProvider.GetRequiredService<INotificationRetryScheduler>();
            NotificationsDbContext? dbContext = scope.ServiceProvider.GetService<NotificationsDbContext>();

            await using IDbContextTransaction? transaction = dbContext is not null
                ? await dbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false)
                : null;

            DateTimeOffset asOfUtc = _timeProvider.GetUtcNow();
            IReadOnlyList<NotificationRequest> due = await store
                .ClaimDueFailedBatchAsync(asOfUtc, _options.BatchSize, cancellationToken)
                .ConfigureAwait(false);

            if (due.Count == 0)
            {
                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }

                break;
            }

            List<(NotificationRequestId Id, DateTimeOffset NextRetryAtUtc)> toSchedule = [];

            foreach (NotificationRequest request in due)
            {
                cancellationToken.ThrowIfCancellationRequested();
                processed++;

                EmailSendResult result = await emailSender.SendAsync(
                    new EmailMessage(
                        request.RecipientAddress,
                        request.Subject,
                        request.Body,
                        request.Locale,
                        request.SourceEventId),
                    cancellationToken).ConfigureAwait(false);

                DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
                if (result.Outcome == EmailDeliveryOutcome.Sent)
                {
                    request.MarkSent(nowUtc);
                    sent++;
                }
                else if (result.Outcome == EmailDeliveryOutcome.TransientFailure)
                {
                    request.RecordTransientFailure(result.ErrorMessage ?? "Transient failure", nowUtc, backoff);
                    if (request.Status == NotificationStatus.Failed && request.NextRetryAtUtc is { } nextRetry)
                    {
                        rescheduled++;
                        toSchedule.Add((request.Id, nextRetry));
                    }
                    else
                    {
                        permanentlyFailed++;
                    }
                }
                else
                {
                    request.RecordPermanentFailure(result.ErrorMessage ?? "Permanent failure");
                    permanentlyFailed++;
                }
            }

            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            foreach ((NotificationRequestId id, DateTimeOffset nextRetryAtUtc) in toSchedule)
            {
                await scheduler.ScheduleRetryAsync(id, nextRetryAtUtc, cancellationToken).ConfigureAwait(false);
            }

            NotificationsTelemetry.RetryBatchesExecuted.Add(1);

            if (due.Count < _options.BatchSize)
            {
                break;
            }
        }

        activity?.SetTag("orbit.notifications.retry.processed", processed);
        activity?.SetTag("orbit.notifications.retry.sent", sent);
        activity?.SetTag("orbit.notifications.retry.rescheduled", rescheduled);
        activity?.SetTag("orbit.notifications.retry.permanently_failed", permanentlyFailed);
        NotificationsTelemetry.RetryJobCompleted(_logger, processed, sent, rescheduled, permanentlyFailed);

        return new RetryFailedNotificationsJobResult(processed, sent, rescheduled, permanentlyFailed);
    }

    public async Task<bool> RetrySingleAsync(Guid notificationRequestId, CancellationToken cancellationToken)
    {
        if (notificationRequestId == Guid.Empty)
        {
            return false;
        }

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        INotificationInboxStore store = scope.ServiceProvider.GetRequiredService<INotificationInboxStore>();
        IEmailSender emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        INotificationRetryScheduler scheduler = scope.ServiceProvider.GetRequiredService<INotificationRetryScheduler>();

        NotificationRequest? request = await store
            .FindByIdAsync(NotificationRequestId.From(notificationRequestId), cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        if (request is null
            || request.Channel != NotificationChannel.Email
            || request.Status != NotificationStatus.Failed
            || (request.NextRetryAtUtc is { } scheduledAt && scheduledAt > nowUtc))
        {
            return false;
        }

        EmailSendResult result = await emailSender.SendAsync(
            new EmailMessage(
                request.RecipientAddress,
                request.Subject,
                request.Body,
                request.Locale,
                request.SourceEventId),
            cancellationToken).ConfigureAwait(false);

        nowUtc = _timeProvider.GetUtcNow();
        if (result.Outcome == EmailDeliveryOutcome.Sent)
        {
            request.MarkSent(nowUtc);
        }
        else if (result.Outcome == EmailDeliveryOutcome.TransientFailure)
        {
            request.RecordTransientFailure(result.ErrorMessage ?? "Transient failure", nowUtc, _options.GetBackoffSchedule());
        }
        else
        {
            request.RecordPermanentFailure(result.ErrorMessage ?? "Permanent failure");
        }

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        if (request.Status == NotificationStatus.Failed && request.NextRetryAtUtc is { } nextRetry)
        {
            await scheduler.ScheduleRetryAsync(request.Id, nextRetry, cancellationToken).ConfigureAwait(false);
        }

        return request.Status == NotificationStatus.Sent;
    }
}
