using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Roles.GetUserRoles;
using Orbit.Modules.Identity.Application.UserProfiles.GetMyProfile;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.Dtos;

namespace Orbit.Modules.Identity.Application.PublicApi;

internal sealed class IdentityApi(
    IUserProfileReadRepository userProfileReadRepository,
    IRoleAssignmentReadRepository roleAssignmentReadRepository) : IIdentityApi
{
    public async Task<UserProfileDto?> GetUserProfileAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return null;
        }

        GetMyProfileResponse? profile = await userProfileReadRepository
            .GetByUserIdAsync(userId, cancellationToken)
            .ConfigureAwait(false);

        return profile is null
            ? null
            : new UserProfileDto(
                profile.UserId,
                profile.KeycloakSubjectId,
                profile.Email,
                profile.PhoneNumber,
                profile.DisplayName,
                profile.EmailVerified,
                profile.Status,
                profile.CreatedAt);
    }

    public async Task<bool> IsEmailVerifiedAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return false;
        }

        GetMyProfileResponse? profile = await userProfileReadRepository
            .GetByUserIdAsync(userId, cancellationToken)
            .ConfigureAwait(false);

        return profile is { EmailVerified: true };
    }

    public async Task<bool> IsUserSuspendedAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return false;
        }

        GetUserRolesResponse? roles = await roleAssignmentReadRepository
            .GetByUserIdAsync(userId, cancellationToken)
            .ConfigureAwait(false);

        return roles is { IsSuspended: true };
    }

    public async Task<IReadOnlyList<string>> GetUserRolesAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return [];
        }

        GetUserRolesResponse? roles = await roleAssignmentReadRepository
            .GetByUserIdAsync(userId, cancellationToken)
            .ConfigureAwait(false);

        return roles?.Roles ?? [];
    }
}
