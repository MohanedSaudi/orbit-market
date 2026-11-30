using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Application.Abstractions;

internal interface IKeycloakRoleSynchronizer
{
    Task<Result> GrantRoleAsync(string keycloakSubjectId, string roleName, CancellationToken cancellationToken);

    Task<Result> RevokeRoleAsync(string keycloakSubjectId, string roleName, CancellationToken cancellationToken);

    Task<Result> DisableUserAsync(string keycloakSubjectId, CancellationToken cancellationToken);

    Task<Result> EnableUserAsync(string keycloakSubjectId, CancellationToken cancellationToken);
}
