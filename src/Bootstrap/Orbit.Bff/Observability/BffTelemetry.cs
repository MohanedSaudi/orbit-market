using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Orbit.Bff.Observability;

internal static class BffTelemetry
{
    public const string ServiceName = "Orbit.Bff";

    public static readonly ActivitySource ActivitySource = new(ServiceName);

    public static readonly Meter Meter = new(ServiceName);

    public static readonly Counter<long> CsrfBlocked =
        Meter.CreateCounter<long>("orbit.bff.csrf.blocked", description: "Requests rejected by BFF CSRF or Origin enforcement.");

    public static readonly Counter<long> TokenRefreshSuccess =
        Meter.CreateCounter<long>("orbit.bff.token.refresh.success", description: "Successful server-side OIDC refresh token rotations.");

    public static readonly Counter<long> TokenRefreshFailure =
        Meter.CreateCounter<long>("orbit.bff.token.refresh.failure", description: "Failed server-side OIDC refresh token rotations.");

    public static readonly Counter<long> BackchannelLogoutReceived =
        Meter.CreateCounter<long>("orbit.bff.backchannel_logout.received", description: "Validated OIDC back-channel logout events processed.");

    public static readonly Counter<long> RefreshTokenReuseDetected =
        Meter.CreateCounter<long>("orbit.bff.token.refresh.reuse_detected", description: "Refresh token reuse / invalid_grant detections during server-side token rotation.");

    public static readonly Counter<long> RateLimitBlocked =
        Meter.CreateCounter<long>("orbit.bff.rate_limit.blocked", description: "Requests rejected by BFF Redis rate limiting on login, OTP, or checkout.");
}

internal static partial class BffLog
{
    [LoggerMessage(EventId = 1001, Level = LogLevel.Warning, Message = "BFF CSRF rejected {Method} {Path}: {Reason}")]
    public static partial void CsrfRejected(ILogger logger, string method, string path, string reason);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Warning, Message = "BFF ticket unprotect failed for session key; treating session as invalid.")]
    public static partial void TicketUnprotectFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 1003, Level = LogLevel.Information, Message = "BFF refreshed access token server-side for session.")]
    public static partial void TokenRefreshed(ILogger logger);

    [LoggerMessage(EventId = 1004, Level = LogLevel.Warning, Message = "BFF token refresh failed with status {StatusCode}; revoking local session.")]
    public static partial void TokenRefreshFailed(ILogger logger, int statusCode);

    [LoggerMessage(EventId = 1005, Level = LogLevel.Information, Message = "BFF processed back-channel logout for sid {Sid}; purged {PurgedCount} session(s).")]
    public static partial void BackchannelLogoutProcessed(ILogger logger, string sid, int purgedCount);

    [LoggerMessage(EventId = 1006, Level = LogLevel.Warning, Message = "BFF failed to forward back-channel logout to Orbit.Api: status {StatusCode}.")]
    public static partial void BackchannelLogoutForwardFailed(ILogger logger, int statusCode);

    [LoggerMessage(EventId = 1007, Level = LogLevel.Warning, Message = "BFF detected refresh token reuse (invalid_grant) for sid {Sid}; revoking session and raising security incident.")]
    public static partial void RefreshTokenReuseDetected(ILogger logger, string sid);

    [LoggerMessage(EventId = 1008, Level = LogLevel.Warning, Message = "BFF failed to deliver refresh-token reuse security incident callback to Orbit.Api: status {StatusCode}.")]
    public static partial void SecurityIncidentCallbackFailed(ILogger logger, int statusCode);

    [LoggerMessage(EventId = 1009, Level = LogLevel.Warning, Message = "BFF rate limit exceeded for policy {Policy} on {Method} {Path}; retry after {RetryAfterSeconds}s.")]
    public static partial void RateLimitRejected(ILogger logger, string policy, string method, string path, int retryAfterSeconds);
}
