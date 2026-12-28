using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Infrastructure.Persistence;

namespace Orbit.Modules.Identity.Infrastructure.Sessions;

internal sealed class UserSessionRepository(IdentityDbContext dbContext) : IUserSessionRepository
{
    public Task<UserSession?> GetByIdAsync(UserSessionId id, CancellationToken cancellationToken) =>
        dbContext.UserSessions.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<UserSession?> GetByKeycloakSessionIdAsync(string keycloakSessionId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakSessionId);
        string trimmed = keycloakSessionId.Trim();
        return dbContext.UserSessions.SingleOrDefaultAsync(x => x.KeycloakSessionId == trimmed, cancellationToken);
    }

    public async Task<IReadOnlyList<UserSession>> GetActiveByUserIdAsync(UserId userId, CancellationToken cancellationToken) =>
        await dbContext.UserSessions
            .Where(x => x.UserId == userId && x.Status == SessionStatus.Active)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<UserSession>> GetAllByUserIdAsync(UserId userId, CancellationToken cancellationToken) =>
        await dbContext.UserSessions
            .Where(x => x.UserId == userId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task AddAsync(UserSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        await dbContext.UserSessions.AddAsync(session, cancellationToken).ConfigureAwait(false);
    }
}
