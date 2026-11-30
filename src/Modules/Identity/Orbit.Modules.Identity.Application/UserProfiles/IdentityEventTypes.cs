namespace Orbit.Modules.Identity.Application.UserProfiles;

internal static class IdentityEventTypes
{
    public const string UserRegistered = "identity.user-registered";
    public const string EmailVerified = "identity.email-verified";
    public const string UserSuspended = "identity.user-suspended";
    public const string SessionRevoked = "identity.session-revoked";
    public const string SecurityIncidentRaised = "identity.security-incident-raised";
    public const string PasswordChanged = "identity.password-changed";
    public const string MfaEnrolled = "identity.mfa-enrolled";
    public const string AccountLocked = "identity.account-locked";
}
