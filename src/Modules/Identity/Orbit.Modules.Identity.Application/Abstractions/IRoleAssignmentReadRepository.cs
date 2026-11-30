using Orbit.Modules.Identity.Application.Roles.GetUserRoles;

namespace Orbit.Modules.Identity.Application.Abstractions;

internal interface IRoleAssignmentReadRepository
{
    Task<GetUserRolesResponse?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken);
}
