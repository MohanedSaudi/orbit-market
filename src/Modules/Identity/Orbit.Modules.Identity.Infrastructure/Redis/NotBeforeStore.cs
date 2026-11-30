using System.Globalization;

using Orbit.Modules.Identity.Application.Abstractions;

using StackExchange.Redis;

namespace Orbit.Modules.Identity.Infrastructure.Redis;

internal sealed class NotBeforeStore(IConnectionMultiplexer connectionMultiplexer) : INotBeforeStore
{
    public const string KeyPrefix = "orbit:revoked:nbf";

    public async Task SetNotBeforeAsync(
        string keycloakSubjectId,
        DateTimeOffset notBeforeUtc,
        TimeSpan ttl,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakSubjectId);
        cancellationToken.ThrowIfCancellationRequested();

        IDatabase database = connectionMultiplexer.GetDatabase();
        string value = notBeforeUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        await database.StringSetAsync(BuildKey(keycloakSubjectId), value, ttl).ConfigureAwait(false);
    }

    public async Task<DateTimeOffset?> GetNotBeforeAsync(
        string keycloakSubjectId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakSubjectId);
        cancellationToken.ThrowIfCancellationRequested();

        IDatabase database = connectionMultiplexer.GetDatabase();
        RedisValue value = await database.StringGetAsync(BuildKey(keycloakSubjectId)).ConfigureAwait(false);
        if (!value.HasValue || !long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long unixSeconds))
        {
            return null;
        }

        return DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
    }

    private static string BuildKey(string keycloakSubjectId) =>
        $"{KeyPrefix}:{keycloakSubjectId.Trim()}";
}
