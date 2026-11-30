namespace Orbit.Bff.Sessions;

internal interface IBffSessionBackend
{
    Task<byte[]?> GetTicketAsync(string key, CancellationToken cancellationToken);

    Task SetTicketAsync(
        string key,
        byte[] protectedTicket,
        TimeSpan ttl,
        string? oidcSessionId,
        CancellationToken cancellationToken);

    Task RemoveTicketAsync(string key, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> RemoveByOidcSessionIdAsync(string oidcSessionId, CancellationToken cancellationToken);

    Task MarkOidcSessionRevokedAsync(string oidcSessionId, TimeSpan ttl, CancellationToken cancellationToken);

    Task<bool> IsOidcSessionRevokedAsync(string oidcSessionId, CancellationToken cancellationToken);

    Task<IAsyncDisposable?> TryAcquireRefreshLockAsync(string key, TimeSpan ttl, CancellationToken cancellationToken);
}
