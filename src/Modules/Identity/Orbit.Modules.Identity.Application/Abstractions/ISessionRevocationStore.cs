namespace Orbit.Modules.Identity.Application.Abstractions;

internal interface ISessionRevocationStore
{
    Task RevokeSessionAsync(
        string keycloakSessionId,
        TimeSpan ttl,
        CancellationToken cancellationToken);

    Task RevokeSessionsAsync(
        IReadOnlyCollection<string> keycloakSessionIds,
        TimeSpan ttl,
        CancellationToken cancellationToken);

    Task<bool> IsSessionRevokedAsync(
        string keycloakSessionId,
        CancellationToken cancellationToken);
}
