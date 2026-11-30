namespace Orbit.Modules.Identity.Application.UserProfiles;

internal static class IdentityEventTypes
{
    public const string UserRegistered = "identity.user-registered";
    public const string EmailVerified = "identity.email-verified";
    public const string UserSuspended = "identity.user-suspended";
    public const string SessionRevoked = "identity.session-revoked";
}
