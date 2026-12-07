using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Notifications;

public sealed record NotificationRequestId : StronglyTypedId
{
    private NotificationRequestId(Guid value)
        : base(value)
    {
    }

    public static NotificationRequestId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static NotificationRequestId From(Guid value) => new(value);
}

internal enum NotificationChannel
{
    Email = 1,
    InApp = 2,
}

internal enum NotificationStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2,
    PermanentlyFailed = 3,
}

internal sealed class NotificationRequest : AggregateRoot<NotificationRequestId>
{
    private const int MaxErrorLength = 2000;

    private NotificationRequest()
    {
        RecipientAddress = string.Empty;
        Locale = "en";
        TemplateKey = string.Empty;
        Subject = string.Empty;
        Body = string.Empty;
    }

    private NotificationRequest(
        NotificationRequestId id,
        Guid sourceEventId,
        NotificationChannel channel,
        Guid recipientUserId,
        string recipientAddress,
        string locale,
        string templateKey,
        string subject,
        string body,
        DateTimeOffset createdAtUtc,
        int maxAttempts)
        : base(id)
    {
        SourceEventId = sourceEventId;
        Channel = channel;
        RecipientUserId = recipientUserId;
        RecipientAddress = recipientAddress;
        Locale = locale;
        TemplateKey = templateKey;
        Subject = subject;
        Body = body;
        Status = NotificationStatus.Pending;
        AttemptCount = 0;
        MaxAttempts = maxAttempts;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid SourceEventId { get; private set; }

    public NotificationChannel Channel { get; private set; }

    public Guid RecipientUserId { get; private set; }

    public string RecipientAddress { get; private set; }

    public string Locale { get; private set; }

    public string TemplateKey { get; private set; }

    public string Subject { get; private set; }

    public string Body { get; private set; }

    public NotificationStatus Status { get; private set; }

    public int AttemptCount { get; private set; }

    public int MaxAttempts { get; private set; }

    public DateTimeOffset? NextRetryAtUtc { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset? SentAtUtc { get; private set; }

    public static Result<NotificationRequest> Create(
        Guid sourceEventId,
        NotificationChannel channel,
        Guid recipientUserId,
        string recipientAddress,
        string locale,
        string templateKey,
        string subject,
        string body,
        TimeProvider timeProvider,
        int maxAttempts = 5)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (sourceEventId == Guid.Empty)
        {
            return Error.Validation("Notifications.EmptySourceEventId", "Source event ID is required.");
        }

        if (recipientUserId == Guid.Empty)
        {
            return Error.Validation("Notifications.EmptyRecipientUserId", "Recipient user ID is required.");
        }

        if (channel == NotificationChannel.Email && string.IsNullOrWhiteSpace(recipientAddress))
        {
            return Error.Validation("Notifications.EmptyRecipientAddress", "Recipient email address is required.");
        }

        if (string.IsNullOrWhiteSpace(templateKey) || string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(body))
        {
            return Error.Validation("Notifications.InvalidContent", "Template key, subject, and body are required.");
        }

        if (maxAttempts < 1)
        {
            return Error.Validation("Notifications.InvalidMaxAttempts", "MaxAttempts must be at least 1.");
        }

        string normalizedLocale = NormalizeLocale(locale);
        DateTimeOffset nowUtc = timeProvider.GetUtcNow();

        return Result.Success(new NotificationRequest(
            NotificationRequestId.New(timeProvider),
            sourceEventId,
            channel,
            recipientUserId,
            recipientAddress.Trim(),
            normalizedLocale,
            templateKey.Trim(),
            subject.Trim(),
            body,
            nowUtc,
            maxAttempts));
    }

    public Result MarkSent(DateTimeOffset sentAtUtc)
    {
        if (Status == NotificationStatus.Sent)
        {
            return Result.Success();
        }

        if (Status == NotificationStatus.PermanentlyFailed)
        {
            return Error.Conflict("Notifications.AlreadyPermanentlyFailed", "Cannot mark a permanently failed notification as sent.");
        }

        Status = NotificationStatus.Sent;
        SentAtUtc = sentAtUtc.ToUniversalTime();
        NextRetryAtUtc = null;
        LastError = null;
        return Result.Success();
    }

    public Result RecordTransientFailure(
        string error,
        DateTimeOffset failedAtUtc,
        IReadOnlyList<TimeSpan> backoffSchedule)
    {
        ArgumentNullException.ThrowIfNull(backoffSchedule);
        if (backoffSchedule.Count == 0)
        {
            return Error.Validation("Notifications.EmptyBackoffSchedule", "Backoff schedule cannot be empty.");
        }

        if (Status == NotificationStatus.Sent)
        {
            return Error.Conflict("Notifications.AlreadySent", "Cannot record failure on a sent notification.");
        }

        AttemptCount++;
        LastError = TruncateError(error);

        if (AttemptCount >= MaxAttempts)
        {
            Status = NotificationStatus.PermanentlyFailed;
            NextRetryAtUtc = null;
            return Result.Success();
        }

        int delayIndex = Math.Min(AttemptCount - 1, backoffSchedule.Count - 1);
        TimeSpan delay = backoffSchedule[delayIndex];
        Status = NotificationStatus.Failed;
        NextRetryAtUtc = failedAtUtc.ToUniversalTime().Add(delay);
        return Result.Success();
    }

    public Result RecordPermanentFailure(string error)
    {
        if (Status == NotificationStatus.Sent)
        {
            return Error.Conflict("Notifications.AlreadySent", "Cannot mark a sent notification as permanently failed.");
        }

        AttemptCount++;
        Status = NotificationStatus.PermanentlyFailed;
        NextRetryAtUtc = null;
        LastError = TruncateError(error);
        return Result.Success();
    }

    public void AnonymizePii()
    {
        RecipientAddress = Channel == NotificationChannel.Email ? "ANONYMIZED" : string.Empty;
        Subject = "ANONYMIZED";
        Body = "ANONYMIZED";
        LastError = null;
    }

    internal static string NormalizeLocale(string? locale) =>
        !string.IsNullOrWhiteSpace(locale) && locale.Trim().StartsWith("ar", StringComparison.OrdinalIgnoreCase)
            ? "ar"
            : "en";

    private static string TruncateError(string? error)
    {
        string text = string.IsNullOrWhiteSpace(error) ? "Unknown delivery error" : error.Trim();
        return text.Length <= MaxErrorLength ? text : text[..MaxErrorLength];
    }
}
