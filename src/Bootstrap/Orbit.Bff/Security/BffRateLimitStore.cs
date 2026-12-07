using System.Collections.Concurrent;

using Microsoft.Extensions.Options;

using StackExchange.Redis;

namespace Orbit.Bff.Security;

internal readonly record struct BffRateLimitDecision(
    bool IsAllowed,
    int Limit,
    int Remaining,
    int RetryAfterSeconds);

internal interface IBffRateLimitStore
{
    ValueTask<BffRateLimitDecision> EvaluateAsync(
        string policyName,
        string partitionKey,
        int permitLimit,
        TimeSpan window,
        CancellationToken cancellationToken);
}

internal sealed class RedisBffRateLimitStore(
    IConnectionMultiplexer multiplexer,
    TimeProvider timeProvider,
    IOptions<BffOptions> options) : IBffRateLimitStore
{
    private const string FixedWindowIncrementScript =
        "local current = redis.call('INCR', KEYS[1]) " +
        "if current == 1 then redis.call('PEXPIRE', KEYS[1], ARGV[1]) end " +
        "local ttl = redis.call('PTTL', KEYS[1]) " +
        "return { current, ttl }";

    private readonly BffRateLimitOptions _options = options.Value.RateLimiting;

    public async ValueTask<BffRateLimitDecision> EvaluateAsync(
        string policyName,
        string partitionKey,
        int permitLimit,
        TimeSpan window,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        long windowSeconds = Math.Max(1L, (long)Math.Ceiling(window.TotalSeconds));
        long windowMs = windowSeconds * 1000L;
        long nowUnixSeconds = timeProvider.GetUtcNow().ToUnixTimeSeconds();
        long bucket = nowUnixSeconds / windowSeconds;
        string redisKey = $"{_options.KeyPrefix}:{policyName}:{partitionKey}:{bucket}";

        IDatabase db = multiplexer.GetDatabase();
        RedisResult rawResult = await db.ScriptEvaluateAsync(
            FixedWindowIncrementScript,
            [(RedisKey)redisKey],
            [(RedisValue)windowMs]).ConfigureAwait(false);

        RedisResult[] values = (RedisResult[]?)rawResult ?? [];
        long count = values.Length > 0 ? (long)values[0] : 1L;
        long ttlMs = values.Length > 1 ? (long)values[1] : windowMs;
        if (ttlMs <= 0)
        {
            ttlMs = windowMs;
        }

        bool allowed = count <= permitLimit;
        int remaining = Math.Max(0, permitLimit - (int)Math.Min(count, int.MaxValue));
        int retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(ttlMs / 1000.0));
        return new BffRateLimitDecision(allowed, permitLimit, remaining, retryAfterSeconds);
    }
}

internal sealed class InMemoryBffRateLimitStore(TimeProvider timeProvider) : IBffRateLimitStore
{
    private readonly ConcurrentDictionary<string, CounterEntry> _counters = new(StringComparer.Ordinal);

    public ValueTask<BffRateLimitDecision> EvaluateAsync(
        string policyName,
        string partitionKey,
        int permitLimit,
        TimeSpan window,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        long windowSeconds = Math.Max(1L, (long)Math.Ceiling(window.TotalSeconds));
        long nowUnixSeconds = timeProvider.GetUtcNow().ToUnixTimeSeconds();
        long bucket = nowUnixSeconds / windowSeconds;
        long bucketEndUnixSeconds = (bucket + 1) * windowSeconds;
        string key = $"{policyName}:{partitionKey}:{bucket}";

        CounterEntry entry = _counters.GetOrAdd(key, _ => new CounterEntry(bucketEndUnixSeconds));
        int count = Interlocked.Increment(ref entry.Count);

        if (_counters.Count > 1024)
        {
            PruneExpired(nowUnixSeconds);
        }

        bool allowed = count <= permitLimit;
        int remaining = Math.Max(0, permitLimit - count);
        int retryAfterSeconds = Math.Max(1, (int)(bucketEndUnixSeconds - nowUnixSeconds));
        return ValueTask.FromResult(new BffRateLimitDecision(allowed, permitLimit, remaining, retryAfterSeconds));
    }

    private void PruneExpired(long nowUnixSeconds)
    {
        foreach (KeyValuePair<string, CounterEntry> pair in _counters)
        {
            if (pair.Value.ExpiresAtUnixSeconds <= nowUnixSeconds)
            {
                _counters.TryRemove(pair.Key, out _);
            }
        }
    }

    private sealed class CounterEntry(long expiresAtUnixSeconds)
    {
        public long ExpiresAtUnixSeconds { get; } = expiresAtUnixSeconds;

        public int Count;
    }
}
