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
}
