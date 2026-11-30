using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Application.Security;

internal static class SecurityApplicationErrors
{
    public static readonly Error UserProfileNotFound = Error.NotFound(
        "Identity.Security.UserProfileNotFound",
        "User profile was not found for the specified Keycloak subject.");
}
