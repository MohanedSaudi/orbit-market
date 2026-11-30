namespace Orbit.Modules.Identity.Domain.UserProfiles;

internal interface IUserProfileRepository
{
    Task<UserProfile?> GetByIdAsync(UserId id, CancellationToken cancellationToken);

    Task<UserProfile?> GetByKeycloakSubjectIdAsync(string keycloakSubjectId, CancellationToken cancellationToken);

    Task<UserProfile?> GetByEmailAsync(Email email, CancellationToken cancellationToken);

    Task AddAsync(UserProfile profile, CancellationToken cancellationToken);
}
