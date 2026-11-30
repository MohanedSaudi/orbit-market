using Microsoft.Extensions.Options;

using Orbit.Bff.Security;

using StackExchange.Redis;

namespace Orbit.Bff.Sessions;

internal sealed class RedisBffSessionBackend(
    IConnectionMultiplexer multiplexer,
    IOptions<BffSessionOptions> options) : IBffSessionBackend
{
    private const string ReleaseLockLuaScript =
        "if redis.call('get', KEYS[1]) == ARGV[1] then return redis.call('del', KEYS[1]) else return 0 end";

    private readonly BffSessionOptions _options = options.Value;

    public async Task<byte[]?> GetTicketAsync(string key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IDatabase db = multiplexer.GetDatabase();
        RedisValue value = await db.StringGetAsync(SessionKey(key));
        return value.HasValue ? (byte[]?)value : null;
    }

    public async Task SetTicketAsync(
        string key,
        byte[] protectedTicket,
        TimeSpan ttl,
        string? oidcSessionId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IDatabase db = multiplexer.GetDatabase();
        await db.StringSetAsync(SessionKey(key), protectedTicket, ttl);

        if (!string.IsNullOrWhiteSpace(oidcSessionId))
        {
            string sidKey = SidIndexKey(oidcSessionId);
            await db.SetAddAsync(sidKey, key);
            await db.KeyExpireAsync(sidKey, ttl);
        }
    }

    public async Task RemoveTicketAsync(string key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IDatabase db = multiplexer.GetDatabase();
        await db.KeyDeleteAsync(SessionKey(key));
    }

    public async Task<IReadOnlyList<string>> RemoveByOidcSessionIdAsync(string oidcSessionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IDatabase db = multiplexer.GetDatabase();
        string sidKey = SidIndexKey(oidcSessionId);
        RedisValue[] members = await db.SetMembersAsync(sidKey);

        List<string> removed = new(members.Length);
        if (members.Length > 0)
        {
            RedisKey[] keysToDelete = [.. members.Select(m => (RedisKey)SessionKey(m.ToString()))];
            await db.KeyDeleteAsync(keysToDelete);
            foreach (RedisValue member in members)
            {
                removed.Add(member.ToString());
            }
        }

        await db.KeyDeleteAsync(sidKey);
        return removed;
    }

    public async Task MarkOidcSessionRevokedAsync(string oidcSessionId, TimeSpan ttl, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IDatabase db = multiplexer.GetDatabase();
        await db.StringSetAsync(RevokedSidKey(oidcSessionId), "1", ttl);
    }

    public async Task<bool> IsOidcSessionRevokedAsync(string oidcSessionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IDatabase db = multiplexer.GetDatabase();
        return await db.KeyExistsAsync(RevokedSidKey(oidcSessionId));
    }

    public async Task<IAsyncDisposable?> TryAcquireRefreshLockAsync(string key, TimeSpan ttl, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IDatabase db = multiplexer.GetDatabase();
        string lockKey = RefreshLockKey(key);
        string lockToken = Guid.CreateVersion7().ToString("N");
        bool acquired = await db.StringSetAsync(lockKey, lockToken, ttl, When.NotExists);
        return acquired ? new RedisLockHandle(db, lockKey, lockToken) : null;
    }

    private string SessionKey(string key) => $"{_options.KeyPrefix}:session:{key}";

    private string SidIndexKey(string oidcSessionId) => $"{_options.KeyPrefix}:sid:{oidcSessionId}";

    private string RefreshLockKey(string key) => $"{_options.KeyPrefix}:lock:{key}";

    private string RevokedSidKey(string oidcSessionId) => $"{_options.RevokedSidKeyPrefix}:{oidcSessionId}";

    private sealed class RedisLockHandle(IDatabase db, string lockKey, string lockToken) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await db.ScriptEvaluateAsync(ReleaseLockLuaScript, [(RedisKey)lockKey], [(RedisValue)lockToken]);
        }
    }
}
