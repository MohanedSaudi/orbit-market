using System.Diagnostics;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;

namespace Orbit.Modules.Identity.Application.UserProfiles.GetMyProfile;

internal sealed class GetMyProfileQueryHandler(
    IUserProfileReadRepository readRepository) : IQueryHandler<GetMyProfileQuery, GetMyProfileResponse>
{
    public async Task<Result<GetMyProfileResponse>> HandleAsync(
        GetMyProfileQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.get_my_profile");

        GetMyProfileResponse? profile = await readRepository
            .GetByKeycloakSubjectIdAsync(request.KeycloakSubjectId.Trim(), cancellationToken)
            .ConfigureAwait(false);

        if (profile is null)
        {
            IdentityTelemetry.ProfileReads.Add(1, new KeyValuePair<string, object?>("outcome", "not_found"));
            return UserProfileApplicationErrors.NotFound;
        }

        IdentityTelemetry.ProfileReads.Add(1, new KeyValuePair<string, object?>("outcome", "found"));
        return Result.Success(profile);
    }
}
