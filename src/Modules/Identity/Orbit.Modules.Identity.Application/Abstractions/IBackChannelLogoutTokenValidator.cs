using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Application.Abstractions;

internal sealed record BackChannelLogoutClaims(
    string? KeycloakSubjectId,
    string? KeycloakSessionId,
    string? TokenId);

internal interface IBackChannelLogoutTokenValidator
{
    Task<Result<BackChannelLogoutClaims>> ValidateAsync(
        string logoutToken,
        CancellationToken cancellationToken);
}
