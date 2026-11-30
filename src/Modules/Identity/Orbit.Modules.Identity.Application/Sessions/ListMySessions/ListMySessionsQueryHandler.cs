using System.Diagnostics;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Application.UserProfiles.GetMyProfile;
using Orbit.Modules.Identity.Contracts.Dtos;

namespace Orbit.Modules.Identity.Application.Sessions.ListMySessions;

internal sealed class ListMySessionsQueryHandler(
    IUserProfileReadRepository userProfileReadRepository,
    ISessionReadRepository sessionReadRepository) : IQueryHandler<ListMySessionsQuery, ListMySessionsResponse>
{
    public async Task<Result<ListMySessionsResponse>> HandleAsync(
        ListMySessionsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.list_my_sessions");

        GetMyProfileResponse? profile = await userProfileReadRepository
            .GetByKeycloakSubjectIdAsync(request.KeycloakSubjectId.Trim(), cancellationToken)
            .ConfigureAwait(false);

        if (profile is null)
        {
            return SessionApplicationErrors.UserProfileNotFound;
        }

        IReadOnlyList<UserSessionDto> sessions = await sessionReadRepository
            .GetActiveSessionsByUserIdAsync(profile.UserId, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(new ListMySessionsResponse(sessions));
    }
}
