using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Notifications;

internal static partial class NotificationsTelemetry
{
    public const string SourceName = "Orbit.Modules.Notifications";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    public static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> EmailsSent = Meter.CreateCounter<long>(
        "orbit.notifications.emails.sent",
        unit: "{email}",
        description: "Count of emails sent successfully.");

    public static readonly Counter<long> EmailsFailed = Meter.CreateCounter<long>(
        "orbit.notifications.emails.failed",
        unit: "{email}",
        description: "Count of failed email delivery attempts.");

    public static readonly Counter<long> DuplicateEventsSkipped = Meter.CreateCounter<long>(
        "orbit.notifications.inbox.duplicates_skipped",
        unit: "{event}",
        description: "Count of duplicate notification events skipped by inbox deduplication.");

    public static readonly Counter<long> RetryBatchesExecuted = Meter.CreateCounter<long>(
        "orbit.notifications.retry_job.batches",
        unit: "{batch}",
        description: "Count of retry job batches executed.");

    public static readonly Counter<long> SuppressedByPreference = Meter.CreateCounter<long>(
        "orbit.notifications.preferences.suppressed",
        unit: "{notification}",
        description: "Count of notifications suppressed by user preferences.");

    public static readonly Counter<long> EventsConsumed = Meter.CreateCounter<long>(
        "orbit.notifications.consumers.processed",
        unit: "{event}",
        description: "Count of integration events processed by Notifications consumers.");

    public static string MaskEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "***";
        }

        int at = email.IndexOf('@', StringComparison.Ordinal);
        if (at <= 1)
        {
            return "***";
        }

        return string.Concat(email[0], "***", email[at..]);
    }

    [LoggerMessage(
        EventId = 6101,
        Level = LogLevel.Information,
        Message = "Email sent via {Provider} to {MaskedRecipient} for event {EventId} (locale={Locale})")]
    public static partial void EmailSent(ILogger logger, string provider, string maskedRecipient, Guid eventId, string locale);

    [LoggerMessage(
        EventId = 6102,
        Level = LogLevel.Warning,
        Message = "Email delivery failed ({Outcome}) via {Provider} to {MaskedRecipient} for event {EventId}: {Error}")]
    public static partial void EmailDeliveryFailed(ILogger logger, string outcome, string provider, string maskedRecipient, Guid eventId, string error);

    [LoggerMessage(
        EventId = 6103,
        Level = LogLevel.Information,
        Message = "Skipped duplicate notification event {EventId} ({EventType})")]
    public static partial void DuplicateEventSkipped(ILogger logger, Guid eventId, string eventType);

    [LoggerMessage(
        EventId = 6104,
        Level = LogLevel.Information,
        Message = "RetryFailedNotificationsJob finished: processed={Processed}, sent={Sent}, rescheduled={Rescheduled}, permanentlyFailed={PermanentlyFailed}")]
    public static partial void RetryJobCompleted(ILogger logger, int processed, int sent, int rescheduled, int permanentlyFailed);

    [LoggerMessage(
        EventId = 6105,
        Level = LogLevel.Information,
        Message = "Suppressed notification for event {EventId} ({EventType}) due to user {UserId} preferences")]
    public static partial void NotificationSuppressedByPreference(ILogger logger, Guid eventId, string eventType, Guid userId);

    [LoggerMessage(
        EventId = 6106,
        Level = LogLevel.Warning,
        Message = "Skipped notification consumer dispatch for event {EventId} ({EventType}): {Reason}")]
    public static partial void ConsumerDispatchSkipped(ILogger logger, Guid eventId, string eventType, string reason);

    [LoggerMessage(
        EventId = 6107,
        Level = LogLevel.Information,
        Message = "Egypt SMS stub accepted message {MessageId} via {Provider} (sender={SenderId}, event={EventId}, enabled={Enabled}, locale={Locale})")]
    public static partial void SmsStubAccepted(
        ILogger logger,
        string messageId,
        string provider,
        string senderId,
        Guid eventId,
        bool enabled,
        string locale);
}
