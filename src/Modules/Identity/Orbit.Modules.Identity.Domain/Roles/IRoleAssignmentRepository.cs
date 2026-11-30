using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Roles;

internal interface IRoleAssignmentRepository
{
    Task<RoleAssignment?> GetByUserIdAsync(UserId userId, CancellationToken cancellationToken);

    Task AddAsync(RoleAssignment assignment, CancellationToken cancellationToken);
}
