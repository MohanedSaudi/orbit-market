using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.Roles;

internal static class RoleAssignmentErrors
{
    public static readonly Error RoleNameRequired = Error.Validation(
        "Identity.Role.NameRequired",
        "Role name is required.");

    public static readonly Error RevocationReasonRequired = Error.Validation(
        "Identity.Role.RevocationReasonRequired",
        "A reason is required to revoke a role.");

    public static readonly Error SuspensionReasonRequired = Error.Validation(
        "Identity.Role.SuspensionReasonRequired",
        "A reason is required to suspend a user.");

    public static readonly Error DuplicateRole = Error.Conflict(
        "Identity.Role.DuplicateRole",
        "The user already holds the specified role.");

    public static readonly Error RoleNotAssigned = Error.NotFound(
        "Identity.Role.NotAssigned",
        "The user does not hold the specified role.");

    public static readonly Error UserSuspended = Error.Conflict(
        "Identity.Role.UserSuspended",
        "Cannot grant roles to a suspended user.");

    public static readonly Error AlreadySuspended = Error.Conflict(
        "Identity.Role.AlreadySuspended",
        "User is already suspended.");

    public static readonly Error NotSuspended = Error.Conflict(
        "Identity.Role.NotSuspended",
        "User is not currently suspended.");

    public static Error UnknownRole(string roleName) => Error.Validation(
        "Identity.Role.Unknown",
        $"Role '{roleName}' is not a supported Orbit role.");
}
