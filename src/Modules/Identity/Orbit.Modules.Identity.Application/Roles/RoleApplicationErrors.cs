using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Application.Roles;

internal static class RoleApplicationErrors
{
    public static readonly Error UserNotFound = Error.NotFound(
        "Identity.Role.UserNotFound",
        "User was not found.");

    public static readonly Error KeycloakSyncFailed = Error.Failure(
        "Identity.Keycloak.RoleSyncFailed",
        "Unable to synchronize role or account status with identity provider.");

    public static readonly Error KeycloakUserNotFound = Error.NotFound(
        "Identity.Keycloak.UserNotFound",
        "User was not found in identity provider.");

    public static readonly Error KeycloakUnauthorized = Error.Unauthorized(
        "Identity.Keycloak.Unauthorized",
        "Identity provider admin request was unauthorized.");

    public static Error KeycloakRoleNotFound(string roleName) => Error.NotFound(
        "Identity.Keycloak.RoleNotFound",
        $"Role '{roleName}' was not found in identity provider.");
}
