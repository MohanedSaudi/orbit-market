using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Identity.Application.UserProfiles.GetMyProfile;

internal sealed record GetMyProfileQuery(string KeycloakSubjectId) : IQuery<GetMyProfileResponse>;
