using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Application.Abstractions;

internal interface IKeycloakSessionClient
{
    Task<Result> RevokeSessionAsync(string keycloakSessionId, CancellationToken cancellationToken);

    Task<Result> LogoutUserAsync(string keycloakSubjectId, CancellationToken cancellationToken);
}
