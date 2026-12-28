using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.Security;

internal static class SecurityEventTypes
{
    public const string RefreshTokenReuse = "RefreshTokenReuse";
    public const string AbnormalLogin = "AbnormalLogin";
    public const string AccountLocked = "AccountLocked";
    public const string PasswordChanged = "PasswordChanged";
    public const string MfaEnrolled = "MfaEnrolled";
}

internal sealed record SecurityEvent
{
    private SecurityEvent()
    {
        EventType = string.Empty;
        Summary = string.Empty;
    }

    private SecurityEvent(
        string eventType,
        string summary,
        string? ipAddress,
        string? userAgent,
        DateTimeOffset occurredAt)
    {
        EventType = eventType;
        Summary = summary;
        IpAddress = ipAddress;
        UserAgent = userAgent;
        OccurredAt = occurredAt;
    }

    public string EventType { get; private set; }

    public string Summary { get; private set; }

    public string? IpAddress { get; private set; }

    public string? UserAgent { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public static Result<SecurityEvent> Create(
        string eventType,
        string summary,
        string? ipAddress,
        string? userAgent,
        DateTimeOffset occurredAt)
    {
        if (string.IsNullOrWhiteSpace(eventType))
        {
            return SecurityIncidentErrors.EventTypeRequired;
        }

        if (string.IsNullOrWhiteSpace(summary))
        {
            return SecurityIncidentErrors.SummaryRequired;
        }

        string? normalizedIp = string.IsNullOrWhiteSpace(ipAddress) ? null : ipAddress.Trim();
        string? normalizedAgent = string.IsNullOrWhiteSpace(userAgent) ? null : userAgent.Trim();

        return Result.Success(new SecurityEvent(
            eventType.Trim(),
            summary.Trim(),
            normalizedIp,
            normalizedAgent,
            occurredAt.ToUniversalTime()));
    }

    public SecurityEvent ScrubPii() => new(EventType, Summary, ipAddress: null, userAgent: null, OccurredAt);
}
