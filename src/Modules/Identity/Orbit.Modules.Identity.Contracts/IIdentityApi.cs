using Orbit.Modules.Identity.Contracts.Dtos;

namespace Orbit.Modules.Identity.Contracts;

public interface IIdentityApi
{
    Task<UserProfileDto?> GetUserProfileAsync(Guid userId, CancellationToken cancellationToken);

    Task<bool> IsEmailVerifiedAsync(Guid userId, CancellationToken cancellationToken);

    Task<bool> IsUserSuspendedAsync(Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> GetUserRolesAsync(Guid userId, CancellationToken cancellationToken);
}
