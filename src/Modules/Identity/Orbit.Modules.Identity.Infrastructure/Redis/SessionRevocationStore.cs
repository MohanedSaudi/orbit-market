using Orbit.Modules.Identity.Application.Abstractions;

using StackExchange.Redis;

namespace Orbit.Modules.Identity.Infrastructure.Redis;

internal sealed class SessionRevocationStore(IConnectionMultiplexer connectionMultiplexer) : ISessionRevocationStore
{
    public const string KeyPrefix = "orbit:revoked:sid";

    public async Task RevokeSessionAsync(
        string keycloakSessionId,
        TimeSpan ttl,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakSessionId);
        cancellationToken.ThrowIfCancellationRequested();

        IDatabase database = connectionMultiplexer.GetDatabase();
        await database.StringSetAsync(BuildKey(keycloakSessionId), "1", ttl).ConfigureAwait(false);
    }

    public async Task RevokeSessionsAsync(
        IReadOnlyCollection<string> keycloakSessionIds,
        TimeSpan ttl,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keycloakSessionIds);
        cancellationToken.ThrowIfCancellationRequested();

        if (keycloakSessionIds.Count == 0)
        {
            return;
        }

        IDatabase database = connectionMultiplexer.GetDatabase();
        Task[] tasks = new Task[keycloakSessionIds.Count];
        int index = 0;

        foreach (string sid in keycloakSessionIds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sid);
            tasks[index++] = database.StringSetAsync(BuildKey(sid), "1", ttl);
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public async Task<bool> IsSessionRevokedAsync(
        string keycloakSessionId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakSessionId);
        cancellationToken.ThrowIfCancellationRequested();

        IDatabase database = connectionMultiplexer.GetDatabase();
        return await database.KeyExistsAsync(BuildKey(keycloakSessionId)).ConfigureAwait(false);
    }

    private static string BuildKey(string keycloakSessionId) =>
        $"{KeyPrefix}:{keycloakSessionId.Trim()}";
}
