using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Notifications.Channels;
using Orbit.Modules.Notifications.Jobs;
using Orbit.Modules.Notifications.Persistence;
using Orbit.Modules.Notifications.Rendering;

namespace Orbit.Modules.Notifications;

internal sealed record NotificationEventInput(
    Guid EventId,
    string EventType,
    Guid RecipientUserId,
    string RecipientEmail,
    string Locale,
    string TemplateKey,
    IReadOnlyDictionary<string, string> Tokens,
    bool IncludeInApp = true,
    bool IncludeEmail = true,
    bool ApplyUserPreferences = false,
    bool BypassEmailOptOut = false,
    bool SkipInboxRecord = false);

internal enum NotificationDispatchOutcome
{
    Sent = 0,
    ScheduledForRetry = 1,
    DuplicateSkipped = 2,
    PermanentlyFailed = 3,
    SuppressedByPreference = 4,
}

internal interface INotificationPiiEraser
{
    Task<int> EraseByUserIdAsync(Guid userId, CancellationToken cancellationToken);
}

internal sealed class PostgresNotificationPiiEraser(
    NotificationsDbContext dbContext) : INotificationPiiEraser
{
    public async Task<int> EraseByUserIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        List<NotificationRequest> requests = await dbContext.NotificationRequests
            .Where(r => r.RecipientUserId == userId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (requests.Count == 0)
        {
            return 0;
        }

        foreach (NotificationRequest request in requests)
        {
            request.AnonymizePii();
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return requests.Count;
    }
}

internal interface INotificationPreferenceStore
{
    Task<Preference?> FindByUserIdAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<Preference>> UpsertAsync(
        Guid userId,
        bool emailEnabled,
        bool inAppEnabled,
        string preferredLocale,
        CancellationToken cancellationToken);

    Task DeleteByUserIdAsync(Guid userId, CancellationToken cancellationToken);
}

internal sealed class PostgresNotificationPreferenceStore(
    NotificationsDbContext dbContext,
    TimeProvider timeProvider) : INotificationPreferenceStore
{
    public Task<Preference?> FindByUserIdAsync(Guid userId, CancellationToken cancellationToken) =>
        dbContext.Preferences.FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

    public async Task<Result<Preference>> UpsertAsync(
        Guid userId,
        bool emailEnabled,
        bool inAppEnabled,
        string preferredLocale,
        CancellationToken cancellationToken)
    {
        Preference? existing = await dbContext.Preferences
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            existing.Update(emailEnabled, inAppEnabled, preferredLocale, timeProvider);
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Result.Success(existing);
        }

        Result<Preference> created = Preference.CreateDefault(userId, preferredLocale, timeProvider);
        if (created.IsFailure)
        {
            return created;
        }

        created.Value.Update(emailEnabled, inAppEnabled, preferredLocale, timeProvider);
        dbContext.Preferences.Add(created.Value);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return created;
    }

    public async Task DeleteByUserIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        Preference? existing = await dbContext.Preferences
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            dbContext.Preferences.Remove(existing);
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}

internal sealed record NotificationDispatchResult(
    NotificationDispatchOutcome Outcome,
    NotificationRequestId? EmailRequestId = null,
    NotificationRequestId? InAppRequestId = null,
    DateTimeOffset? NextRetryAtUtc = null);

internal interface INotificationInboxStore
{
    Task<bool> TryRecordInboxEventAsync(
        Guid eventId,
        string eventType,
        string aggregateId,
        string payload,
        CancellationToken cancellationToken);

    Task AddRequestsAsync(IReadOnlyList<NotificationRequest> requests, CancellationToken cancellationToken);

    Task<NotificationRequest?> FindByIdAsync(NotificationRequestId id, CancellationToken cancellationToken);

    Task<IReadOnlyList<NotificationRequest>> ClaimDueFailedBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public interface INotificationRetryScheduler
{
    Task ScheduleRetryAsync(NotificationRequestId requestId, DateTimeOffset runAtUtc, CancellationToken cancellationToken);
}

internal sealed class NoOpNotificationRetryScheduler : INotificationRetryScheduler
{
    public Task ScheduleRetryAsync(NotificationRequestId requestId, DateTimeOffset runAtUtc, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}

internal sealed class PostgresNotificationInboxStore(
    NotificationsDbContext dbContext,
    TimeProvider timeProvider) : INotificationInboxStore
{
    private const string InsertInboxSql = """
        INSERT INTO notifications.inbox_messages (
            event_id, type, version, occurred_at, aggregate_id, aggregate_version, payload, processed_at)
        VALUES (
            @EventId, @Type, 1, @OccurredAt, @AggregateId, 0, CAST(@Payload AS jsonb), @ProcessedAt)
        ON CONFLICT (event_id) DO NOTHING;
        """;

    private const string ClaimDueFailedSql = """
        SELECT id
        FROM notifications.notification_requests
        WHERE channel = 'Email'
          AND status = 'Failed'
          AND next_retry_at_utc <= @AsOfUtc
        ORDER BY next_retry_at_utc ASC, id ASC
        LIMIT @BatchSize
        FOR UPDATE SKIP LOCKED;
        """;

    public async Task<bool> TryRecordInboxEventAsync(
        Guid eventId,
        string eventType,
        string aggregateId,
        string payload,
        CancellationToken cancellationToken)
    {
        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        DbTransaction? transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();
        int inserted = await connection.ExecuteAsync(new CommandDefinition(
            InsertInboxSql,
            new
            {
                EventId = eventId,
                Type = eventType,
                OccurredAt = nowUtc,
                AggregateId = aggregateId,
                Payload = payload,
                ProcessedAt = nowUtc,
            },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return inserted == 1;
    }

    public Task AddRequestsAsync(IReadOnlyList<NotificationRequest> requests, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        dbContext.NotificationRequests.AddRange(requests);
        return Task.CompletedTask;
    }

    public Task<NotificationRequest?> FindByIdAsync(NotificationRequestId id, CancellationToken cancellationToken) =>
        dbContext.NotificationRequests.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<NotificationRequest>> ClaimDueFailedBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        DbTransaction? transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();
        IEnumerable<Guid> rawIds = await connection.QueryAsync<Guid>(new CommandDefinition(
            ClaimDueFailedSql,
            new { AsOfUtc = asOfUtc.ToUniversalTime(), BatchSize = batchSize },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        NotificationRequestId[] ids = [.. rawIds.Select(NotificationRequestId.From)];
        if (ids.Length == 0)
        {
            return [];
        }

        return await dbContext.NotificationRequests
            .Where(r => ids.Contains(r.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

internal sealed class NotificationDispatchService(
    INotificationInboxStore inboxStore,
    ILocalizedTemplateStore templateStore,
    IEmailSender emailSender,
    INotificationRetryScheduler retryScheduler,
    IOptions<NotificationRetryOptions> retryOptions,
    TimeProvider timeProvider,
    ILogger<NotificationDispatchService> logger,
    INotificationPreferenceStore? preferenceStore = null,
    IConsumerTransactionAccessor? consumerTransactionAccessor = null,
    IConsumerPostCommitScheduler? postCommitScheduler = null)
{
    public async Task<Result<NotificationDispatchResult>> DispatchAsync(
        NotificationEventInput input,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.EventId == Guid.Empty)
        {
            return Error.Validation("Notifications.EmptyEventId", "Event ID is required.");
        }

        using Activity? activity = NotificationsTelemetry.ActivitySource.StartActivity("notifications.dispatch");
        activity?.SetTag("orbit.notifications.event_id", input.EventId);
        activity?.SetTag("orbit.notifications.template_key", input.TemplateKey);

        bool inConsumerTransaction = consumerTransactionAccessor?.HasActiveTransaction == true;
        if (!input.SkipInboxRecord && !inConsumerTransaction)
        {
            string payloadJson = JsonSerializer.Serialize(new { input.TemplateKey, input.Locale, input.RecipientUserId });
            bool acquired = await inboxStore.TryRecordInboxEventAsync(
                input.EventId,
                input.EventType,
                input.RecipientUserId.ToString(),
                payloadJson,
                cancellationToken).ConfigureAwait(false);

            if (!acquired)
            {
                NotificationsTelemetry.DuplicateEventsSkipped.Add(1);
                NotificationsTelemetry.DuplicateEventSkipped(logger, input.EventId, input.EventType);
                return Result.Success(new NotificationDispatchResult(NotificationDispatchOutcome.DuplicateSkipped));
            }
        }

        string effectiveLocale = input.Locale;
        bool includeEmail = input.IncludeEmail;
        bool includeInApp = input.IncludeInApp;

        if (input.ApplyUserPreferences)
        {
            if (string.IsNullOrWhiteSpace(input.RecipientEmail))
            {
                includeEmail = false;
            }

            if (preferenceStore is not null && input.RecipientUserId != Guid.Empty)
            {
                Preference? preference = await preferenceStore
                    .FindByUserIdAsync(input.RecipientUserId, cancellationToken)
                    .ConfigureAwait(false);
                if (preference is not null)
                {
                    effectiveLocale = preference.PreferredLocale;
                    includeEmail = includeEmail && (input.BypassEmailOptOut || preference.EmailEnabled);
                    includeInApp = includeInApp && preference.InAppEnabled;
                }
            }
        }

        if (!includeEmail && !includeInApp)
        {
            NotificationsTelemetry.SuppressedByPreference.Add(1);
            NotificationsTelemetry.NotificationSuppressedByPreference(logger, input.EventId, input.EventType, input.RecipientUserId);
            return Result.Success(new NotificationDispatchResult(NotificationDispatchOutcome.SuppressedByPreference));
        }

        Result<NotificationTemplateDefinition> templateResult = await templateStore
            .ResolveAsync(input.TemplateKey, effectiveLocale, cancellationToken)
            .ConfigureAwait(false);
        if (templateResult.IsFailure)
        {
            return Result.Failure<NotificationDispatchResult>(templateResult.Error);
        }

        Result<RenderedNotification> renderedResult = TemplateRenderer.Render(templateResult.Value, input.Tokens);
        if (renderedResult.IsFailure)
        {
            return Result.Failure<NotificationDispatchResult>(renderedResult.Error);
        }

        RenderedNotification rendered = renderedResult.Value;
        NotificationRetryOptions cfg = retryOptions.Value;
        cfg.Validate();

        List<NotificationRequest> requests = [];
        NotificationRequestId? inAppId = null;

        if (includeInApp)
        {
            Result<NotificationRequest> inAppResult = NotificationRequest.Create(
                input.EventId,
                NotificationChannel.InApp,
                input.RecipientUserId,
                string.Empty,
                rendered.Locale,
                input.TemplateKey,
                rendered.Subject,
                rendered.Body,
                timeProvider,
                maxAttempts: 1);
            if (inAppResult.IsFailure)
            {
                return Result.Failure<NotificationDispatchResult>(inAppResult.Error);
            }

            inAppResult.Value.MarkSent(timeProvider.GetUtcNow());
            requests.Add(inAppResult.Value);
            inAppId = inAppResult.Value.Id;
        }

        if (!includeEmail)
        {
            await inboxStore.AddRequestsAsync(requests, cancellationToken).ConfigureAwait(false);
            await inboxStore.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Result.Success(new NotificationDispatchResult(NotificationDispatchOutcome.Sent, null, inAppId));
        }

        Result<NotificationRequest> emailResult = NotificationRequest.Create(
            input.EventId,
            NotificationChannel.Email,
            input.RecipientUserId,
            input.RecipientEmail,
            rendered.Locale,
            input.TemplateKey,
            rendered.Subject,
            rendered.Body,
            timeProvider,
            cfg.MaxAttempts);
        if (emailResult.IsFailure)
        {
            return Result.Failure<NotificationDispatchResult>(emailResult.Error);
        }

        NotificationRequest emailRequest = emailResult.Value;
        requests.Add(emailRequest);

        await inboxStore.AddRequestsAsync(requests, cancellationToken).ConfigureAwait(false);
        await inboxStore.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        EmailSendResult sendResult = await emailSender.SendAsync(
            new EmailMessage(
                emailRequest.RecipientAddress,
                emailRequest.Subject,
                emailRequest.Body,
                emailRequest.Locale,
                emailRequest.SourceEventId),
            cancellationToken).ConfigureAwait(false);

        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        NotificationDispatchOutcome outcome;
        if (sendResult.Outcome == EmailDeliveryOutcome.Sent)
        {
            emailRequest.MarkSent(nowUtc);
            outcome = NotificationDispatchOutcome.Sent;
        }
        else if (sendResult.Outcome == EmailDeliveryOutcome.TransientFailure)
        {
            emailRequest.RecordTransientFailure(sendResult.ErrorMessage ?? "Transient failure", nowUtc, cfg.GetBackoffSchedule());
            outcome = emailRequest.Status == NotificationStatus.Failed
                ? NotificationDispatchOutcome.ScheduledForRetry
                : NotificationDispatchOutcome.PermanentlyFailed;
        }
        else
        {
            emailRequest.RecordPermanentFailure(sendResult.ErrorMessage ?? "Permanent failure");
            outcome = NotificationDispatchOutcome.PermanentlyFailed;
        }

        await inboxStore.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        if (outcome == NotificationDispatchOutcome.ScheduledForRetry && emailRequest.NextRetryAtUtc is { } nextRetryAt)
        {
            if (inConsumerTransaction && postCommitScheduler is not null)
            {
                NotificationRequestId requestId = emailRequest.Id;
                postCommitScheduler.Enqueue(ct => retryScheduler.ScheduleRetryAsync(requestId, nextRetryAt, ct));
            }
            else
            {
                await retryScheduler.ScheduleRetryAsync(emailRequest.Id, nextRetryAt, cancellationToken).ConfigureAwait(false);
            }
        }

        return Result.Success(new NotificationDispatchResult(outcome, emailRequest.Id, inAppId, emailRequest.NextRetryAtUtc));
    }
}
