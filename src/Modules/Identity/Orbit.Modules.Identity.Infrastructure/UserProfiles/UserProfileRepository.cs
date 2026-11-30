using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Infrastructure.Persistence;

namespace Orbit.Modules.Identity.Infrastructure.UserProfiles;

internal sealed class UserProfileRepository(IdentityDbContext dbContext) : IUserProfileRepository
{
    public Task<UserProfile?> GetByIdAsync(UserId id, CancellationToken cancellationToken) =>
        dbContext.UserProfiles.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<UserProfile?> GetByKeycloakSubjectIdAsync(string keycloakSubjectId, CancellationToken cancellationToken) =>
        dbContext.UserProfiles.SingleOrDefaultAsync(x => x.KeycloakSubjectId == keycloakSubjectId, cancellationToken);

    public Task<UserProfile?> GetByEmailAsync(Email email, CancellationToken cancellationToken) =>
        dbContext.UserProfiles.SingleOrDefaultAsync(x => x.Email == email, cancellationToken);

    public async Task AddAsync(UserProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        await dbContext.UserProfiles.AddAsync(profile, cancellationToken).ConfigureAwait(false);
    }
}
