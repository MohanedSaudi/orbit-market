using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Identity.Application.Observability;

internal static class IdentityTelemetry
{
    public const string ActivitySourceName = "Orbit.Identity";
    public const string MeterName = "Orbit.Identity";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    public static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> Registrations =
        Meter.CreateCounter<long>("orbit.identity.registrations", "{registration}", "User profile registrations by outcome.");

    public static readonly Counter<long> EmailVerifications =
        Meter.CreateCounter<long>("orbit.identity.email_verifications", "{verification}", "Email verification outcomes.");

    public static readonly Counter<long> ProfileReads =
        Meter.CreateCounter<long>("orbit.identity.profile_reads", "{read}", "User profile read queries by outcome.");

    public static readonly Counter<long> Webhooks =
        Meter.CreateCounter<long>("orbit.identity.webhooks", "{webhook}", "Keycloak webhook deliveries by outcome.");

    public static readonly Counter<long> RoleChanges =
        Meter.CreateCounter<long>("orbit.identity.role_changes", "{change}", "Role grant and revoke operations by outcome.");

    public static readonly Counter<long> UserSuspensions =
        Meter.CreateCounter<long>("orbit.identity.user_suspensions", "{action}", "User suspension and reinstatement actions by outcome.");

    public static readonly Counter<long> KeycloakAdminCalls =
        Meter.CreateCounter<long>("orbit.identity.keycloak_admin_calls", "{call}", "Keycloak Admin REST API calls by operation and outcome.");

    public static readonly Counter<long> ConsumerEvents =
        Meter.CreateCounter<long>("orbit.identity.consumer_events", "{event}", "Cross-module integration events processed by Identity.");

    public static readonly Counter<long> Revocations =
        Meter.CreateCounter<long>("orbit.auth.revocations", "{revocation}", "Session and token revocations by source and outcome.");

    public static readonly Counter<long> SecurityIncidents =
        Meter.CreateCounter<long>("orbit.identity.security_incidents", "{incident}", "Security incidents raised by event type and severity.");

    public static readonly Counter<long> SecurityEvents =
        Meter.CreateCounter<long>("orbit.identity.security_events", "{event}", "Security audit events recorded by event type.");

    public static readonly Counter<long> DeletionRequests =
        Meter.CreateCounter<long>("orbit.identity.deletion_requests", "{request}", "Account deletion requests by outcome.");

    public static readonly Counter<long> UserAnonymizations =
        Meter.CreateCounter<long>("orbit.identity.user_anonymizations", "{anonymization}", "Account anonymizations by outcome.");

    public static readonly Counter<long> Impersonations =
        Meter.CreateCounter<long>("orbit.identity.impersonations", "{impersonation}", "Support impersonation lifecycle events by action and outcome.");
}

internal static partial class IdentityLog
{
    [LoggerMessage(
        EventId = 4101,
        Level = LogLevel.Information,
        Message = "User profile '{UserId}' registered (unverified, source={Source}).")]
    public static partial void UserProfileRegistered(ILogger logger, Guid userId, string source);

    [LoggerMessage(
        EventId = 4102,
        Level = LogLevel.Information,
        Message = "Registration suppressed for already-existing account (anti-enumeration, source={Source}).")]
    public static partial void DuplicateRegistrationSuppressed(ILogger logger, string source);

    [LoggerMessage(
        EventId = 4103,
        Level = LogLevel.Information,
        Message = "User profile '{UserId}' email verified.")]
    public static partial void EmailVerified(ILogger logger, Guid userId);

    [LoggerMessage(
        EventId = 4104,
        Level = LogLevel.Debug,
        Message = "Email verification skipped because user profile '{UserId}' is already verified.")]
    public static partial void EmailAlreadyVerified(ILogger logger, Guid userId);

    [LoggerMessage(
        EventId = 4105,
        Level = LogLevel.Warning,
        Message = "Email verification failed because no user profile matched the Keycloak subject.")]
    public static partial void EmailVerificationProfileNotFound(ILogger logger);

    [LoggerMessage(
        EventId = 4106,
        Level = LogLevel.Warning,
        Message = "Keycloak webhook rejected ({Reason}).")]
    public static partial void WebhookRejected(ILogger logger, string reason);

    [LoggerMessage(
        EventId = 4107,
        Level = LogLevel.Information,
        Message = "Keycloak webhook event '{EventId}' ({EventType}) outcome: {Outcome}.")]
    public static partial void WebhookProcessed(ILogger logger, Guid eventId, string eventType, string outcome);

    [LoggerMessage(
        EventId = 4108,
        Level = LogLevel.Information,
        Message = "Role '{RoleName}' granted to user '{UserId}'.")]
    public static partial void RoleGranted(ILogger logger, Guid userId, string roleName);

    [LoggerMessage(
        EventId = 4109,
        Level = LogLevel.Information,
        Message = "Role '{RoleName}' revoked from user '{UserId}' (reason={Reason}).")]
    public static partial void RoleRevoked(ILogger logger, Guid userId, string roleName, string reason);

    [LoggerMessage(
        EventId = 4110,
        Level = LogLevel.Warning,
        Message = "User '{UserId}' suspended (reason={Reason}).")]
    public static partial void UserSuspended(ILogger logger, Guid userId, string reason);

    [LoggerMessage(
        EventId = 4111,
        Level = LogLevel.Information,
        Message = "User '{UserId}' reinstated.")]
    public static partial void UserReinstated(ILogger logger, Guid userId);

    [LoggerMessage(
        EventId = 4112,
        Level = LogLevel.Error,
        Message = "Keycloak synchronization failed for user '{UserId}' during '{Operation}' ({ErrorCode}).")]
    public static partial void KeycloakSyncFailed(ILogger logger, Guid userId, string operation, string errorCode);

    [LoggerMessage(
        EventId = 4113,
        Level = LogLevel.Information,
        Message = "Integration event '{EventId}' ({EventType}) for user '{UserId}' outcome: {Outcome}.")]
    public static partial void ConsumerEventProcessed(ILogger logger, Guid eventId, string eventType, Guid userId, string outcome);

    [LoggerMessage(
        EventId = 4114,
        Level = LogLevel.Information,
        Message = "Staff invitation event '{EventId}' for store '{StoreId}' deferred because no registered user profile matched.")]
    public static partial void StaffInvitationDeferred(ILogger logger, Guid eventId, Guid storeId);

    [LoggerMessage(
        EventId = 4115,
        Level = LogLevel.Information,
        Message = "Session '{SessionId}' revoked for user '{UserId}' (reason={Reason}).")]
    public static partial void SessionRevoked(ILogger logger, Guid sessionId, Guid userId, string reason);

    [LoggerMessage(
        EventId = 4116,
        Level = LogLevel.Warning,
        Message = "Cross-user session revocation blocked (actorUserId={ActorUserId}, targetSessionId={SessionId}).")]
    public static partial void SessionOwnershipViolation(ILogger logger, Guid actorUserId, Guid sessionId);

    [LoggerMessage(
        EventId = 4117,
        Level = LogLevel.Information,
        Message = "All sessions revoked for user '{UserId}' (count={RevokedCount}, reason={Reason}).")]
    public static partial void AllSessionsRevoked(ILogger logger, Guid userId, int revokedCount, string reason);

    [LoggerMessage(
        EventId = 4118,
        Level = LogLevel.Information,
        Message = "Back-channel logout processed (hasSid={HasSid}, hasSub={HasSub}, revokedCount={RevokedCount}).")]
    public static partial void BackChannelLogoutProcessed(ILogger logger, bool hasSid, bool hasSub, int revokedCount);

    [LoggerMessage(
        EventId = 4119,
        Level = LogLevel.Warning,
        Message = "Back-channel logout rejected ({Reason}).")]
    public static partial void BackChannelLogoutRejected(ILogger logger, string reason);

    [LoggerMessage(
        EventId = 4120,
        Level = LogLevel.Warning,
        Message = "Security incident '{IncidentId}' raised for user '{UserId}' (eventType={EventType}, severity={Severity}).")]
    public static partial void SecurityIncidentRaised(ILogger logger, Guid incidentId, Guid userId, string eventType, string severity);

    [LoggerMessage(
        EventId = 4121,
        Level = LogLevel.Information,
        Message = "Password change recorded for user '{UserId}'; revoked {RevokedCount} other session(s).")]
    public static partial void PasswordChangedRecorded(ILogger logger, Guid userId, int revokedCount);

    [LoggerMessage(
        EventId = 4122,
        Level = LogLevel.Information,
        Message = "MFA enrollment recorded for user '{UserId}' (factorType={FactorType}).")]
    public static partial void MfaEnrolledRecorded(ILogger logger, Guid userId, string factorType);

    [LoggerMessage(
        EventId = 4123,
        Level = LogLevel.Warning,
        Message = "Account lockout recorded for user '{UserId}' (incidentId={IncidentId}).")]
    public static partial void AccountLockedRecorded(ILogger logger, Guid userId, Guid incidentId);

    [LoggerMessage(
        EventId = 4124,
        Level = LogLevel.Information,
        Message = "Account deletion requested for user '{UserId}'; grace period ends at {GraceEndsAt}.")]
    public static partial void AccountDeletionRequested(ILogger logger, Guid userId, DateTimeOffset graceEndsAt);

    [LoggerMessage(
        EventId = 4125,
        Level = LogLevel.Information,
        Message = "User '{UserId}' anonymized and {RevokedSessions} active session(s) revoked synchronously.")]
    public static partial void UserAnonymized(ILogger logger, Guid userId, int revokedSessions);

    [LoggerMessage(
        EventId = 4126,
        Level = LogLevel.Information,
        Message = "AnonymizeUsersJob completed: anonymized {TotalAnonymized} user(s) across {BatchesExecuted} batch(es).")]
    public static partial void AnonymizeUsersJobCompleted(ILogger logger, int totalAnonymized, int batchesExecuted);

    [LoggerMessage(
        EventId = 4127,
        Level = LogLevel.Warning,
        Message = "Support impersonation '{ImpersonationId}' started (actor_id={ActorId}, subject_id={SubjectId}, expires_at={ExpiresAt:O}).")]
    public static partial void ImpersonationStarted(ILogger logger, Guid impersonationId, string actorId, string subjectId, DateTimeOffset expiresAt);

    [LoggerMessage(
        EventId = 4128,
        Level = LogLevel.Information,
        Message = "Support impersonation '{ImpersonationId}' ended (actor_id={ActorId}, subject_id={SubjectId}).")]
    public static partial void ImpersonationEnded(ILogger logger, Guid impersonationId, string actorId, string subjectId);
}
