using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Application.Sessions;

internal static class SessionApplicationErrors
{
    public static readonly Error SessionNotFound = Error.NotFound(
        "Identity.Session.NotFound",
        "Session was not found.");

    public static readonly Error SessionForbidden = Error.Forbidden(
        "Identity.Session.Forbidden",
        "You do not have permission to revoke this session.");

    public static readonly Error UserProfileNotFound = Error.NotFound(
        "Identity.Session.UserNotFound",
        "Authenticated user profile was not found.");

    public static readonly Error InvalidLogoutToken = Error.Unauthorized(
        "Identity.Session.InvalidLogoutToken",
        "Back-channel logout token signature or claims are invalid.");

    public static readonly Error KeycloakSessionRevocationFailed = Error.Failure(
        "Identity.Keycloak.SessionRevocationFailed",
        "Unable to revoke session with identity provider.");
}
