using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Infrastructure.Persistence;

namespace Orbit.Modules.Identity.Infrastructure.Security;

internal sealed class SecurityIncidentRepository(IdentityDbContext dbContext) : ISecurityIncidentRepository
{
    public Task<SecurityIncident?> GetByIdAsync(SecurityIncidentId id, CancellationToken cancellationToken) =>
        dbContext.SecurityIncidents.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<IReadOnlyList<SecurityIncident>> GetByUserIdAsync(
        UserId userId,
        CancellationToken cancellationToken)
    {
        return await dbContext.SecurityIncidents
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.OccurredAt)
            .ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public Task AddAsync(SecurityIncident incident, CancellationToken cancellationToken) =>
        dbContext.SecurityIncidents.AddAsync(incident, cancellationToken).AsTask();
}
