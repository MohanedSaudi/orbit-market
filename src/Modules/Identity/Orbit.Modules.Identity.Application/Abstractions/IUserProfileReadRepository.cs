using Orbit.Modules.Identity.Application.UserProfiles.GetMyProfile;

namespace Orbit.Modules.Identity.Application.Abstractions;

internal interface IUserProfileReadRepository
{
    Task<GetMyProfileResponse?> GetByKeycloakSubjectIdAsync(
        string keycloakSubjectId,
        CancellationToken cancellationToken);
}
