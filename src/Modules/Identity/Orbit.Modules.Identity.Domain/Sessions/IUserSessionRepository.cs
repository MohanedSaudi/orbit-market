using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Sessions;

internal interface IUserSessionRepository
{
    Task<UserSession?> GetByIdAsync(UserSessionId id, CancellationToken cancellationToken);

    Task<UserSession?> GetByKeycloakSessionIdAsync(string keycloakSessionId, CancellationToken cancellationToken);

    Task<IReadOnlyList<UserSession>> GetActiveByUserIdAsync(UserId userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<UserSession>> GetAllByUserIdAsync(UserId userId, CancellationToken cancellationToken);

    Task AddAsync(UserSession session, CancellationToken cancellationToken);
}
