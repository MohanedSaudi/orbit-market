using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Application.Abstractions;

internal interface IKeycloakUserProvisioner
{
    Task<Result<string>> CreateUnverifiedUserAsync(
        string email,
        string password,
        string? displayName,
        CancellationToken cancellationToken);
}
