namespace Orbit.Modules.Identity.Application.Roles.GetUserRoles;

internal sealed record GetUserRolesResponse(
    Guid UserId,
    IReadOnlyList<string> Roles,
    bool IsSuspended,
    DateTimeOffset? SuspendedAt,
    string? SuspensionReason);
