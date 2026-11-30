using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Infrastructure.Persistence;

namespace Orbit.Modules.Identity.Infrastructure.Roles;

internal sealed class RoleAssignmentRepository(IdentityDbContext dbContext) : IRoleAssignmentRepository
{
    public Task<RoleAssignment?> GetByUserIdAsync(UserId userId, CancellationToken cancellationToken) =>
        dbContext.RoleAssignments.SingleOrDefaultAsync(x => x.UserId == userId, cancellationToken);

    public async Task AddAsync(RoleAssignment assignment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        await dbContext.RoleAssignments.AddAsync(assignment, cancellationToken).ConfigureAwait(false);
    }
}
