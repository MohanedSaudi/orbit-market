using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Security;

internal interface ISecurityIncidentRepository
{
    Task<SecurityIncident?> GetByIdAsync(SecurityIncidentId id, CancellationToken cancellationToken);

    Task<IReadOnlyList<SecurityIncident>> GetByUserIdAsync(UserId userId, CancellationToken cancellationToken);

    Task AddAsync(SecurityIncident incident, CancellationToken cancellationToken);
}
