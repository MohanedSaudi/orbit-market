namespace Orbit.Modules.Identity.Contracts.Dtos;

public sealed record UserRolesDto(
    Guid UserId,
    IReadOnlyList<string> Roles,
    bool IsSuspended,
    DateTimeOffset? SuspendedAt);
