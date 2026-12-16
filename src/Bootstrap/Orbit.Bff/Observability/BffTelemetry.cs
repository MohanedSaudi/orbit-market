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

    public static readonly Counter<long> ImpersonationSessions =
        Meter.CreateCounter<long>("orbit.bff.impersonation.sessions", description: "Support impersonation session lifecycle events by outcome.");

    public static readonly Counter<long> ImpersonationRequests =
        Meter.CreateCounter<long>("orbit.bff.impersonation.requests", description: "Impersonated requests processed through the BFF.");

    public static readonly Counter<long> ImpersonationMutationsBlocked =
        Meter.CreateCounter<long>("orbit.bff.impersonation.mutations_blocked", description: "Sensitive mutations blocked during support impersonation by guardrail category.");

    public static readonly Counter<long> ImpersonationAuditFailures =
        Meter.CreateCounter<long>("orbit.bff.impersonation.audit_failures", description: "Failed writes to the immutable impersonation audit stream.");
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

    [LoggerMessage(EventId = 1010, Level = LogLevel.Warning, Message = "BFF impersonation '{ImpersonationId}' started (actor_id={ActorId}, subject_id={SubjectId}, expires_at={ExpiresAt:O}).")]
    public static partial void ImpersonationStarted(ILogger logger, Guid impersonationId, string actorId, string subjectId, DateTimeOffset expiresAt);

    [LoggerMessage(EventId = 1011, Level = LogLevel.Information, Message = "BFF impersonation '{ImpersonationId}' request {Method} {Path} responded {StatusCode} (actor_id={ActorId}, subject_id={SubjectId}).")]
    public static partial void ImpersonationRequestProcessed(ILogger logger, Guid impersonationId, string actorId, string subjectId, string method, string path, int statusCode);

    [LoggerMessage(EventId = 1012, Level = LogLevel.Warning, Message = "BFF impersonation '{ImpersonationId}' blocked {Guardrail} mutation {Method} {Path} (actor_id={ActorId}, subject_id={SubjectId}).")]
    public static partial void ImpersonationMutationBlocked(ILogger logger, Guid impersonationId, string actorId, string subjectId, string method, string path, string guardrail);

    [LoggerMessage(EventId = 1013, Level = LogLevel.Information, Message = "BFF impersonation '{ImpersonationId}' expired (actor_id={ActorId}, subject_id={SubjectId}).")]
    public static partial void ImpersonationExpired(ILogger logger, Guid impersonationId, string actorId, string subjectId);

    [LoggerMessage(EventId = 1014, Level = LogLevel.Information, Message = "BFF impersonation '{ImpersonationId}' ended (actor_id={ActorId}, subject_id={SubjectId}).")]
    public static partial void ImpersonationEnded(ILogger logger, Guid impersonationId, string actorId, string subjectId);

    [LoggerMessage(EventId = 1015, Level = LogLevel.Error, Message = "BFF immutable impersonation audit stream write failed for '{ImpersonationId}' (actor_id={ActorId}, subject_id={SubjectId}).")]
    public static partial void ImpersonationAuditWriteFailed(ILogger logger, Guid impersonationId, string actorId, string subjectId, Exception exception);
}
