using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.Sessions;

internal static class SessionErrors
{
    public static readonly Error KeycloakSessionIdRequired = Error.Validation(
        "Identity.Session.KeycloakSessionIdRequired",
        "Keycloak session identifier is required.");

    public static readonly Error RefreshTokenHashRequired = Error.Validation(
        "Identity.Session.RefreshTokenHashRequired",
        "Refresh token hash is required.");

    public static readonly Error InvalidExpiration = Error.Validation(
        "Identity.Session.InvalidExpiration",
        "Session expiration must be in the future.");

    public static readonly Error RevocationReasonRequired = Error.Validation(
        "Identity.Session.RevocationReasonRequired",
        "A reason is required to revoke a session.");

    public static readonly Error AlreadyRevoked = Error.Conflict(
        "Identity.Session.AlreadyRevoked",
        "Session has been revoked and cannot become active again.");

    public static readonly Error Expired = Error.Unauthorized(
        "Identity.Session.Expired",
        "Session has expired.");

    public static readonly Error InvalidRefreshToken = Error.Unauthorized(
        "Identity.Session.InvalidRefreshToken",
        "Presented refresh token does not match the active session.");

    public static readonly Error RefreshTokenReuseDetected = Error.Unauthorized(
        "Identity.Session.RefreshTokenReuseDetected",
        "Refresh token reuse detected; the session has been permanently revoked.");
}
