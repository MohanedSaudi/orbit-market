using Microsoft.Extensions.Logging;

using Orbit.Modules.Catalog.Application.Products.SearchListings;

using StackExchange.Redis;

namespace Orbit.Modules.Catalog.Infrastructure.Caching;

internal sealed class CacheTagInvalidator(
    IConnectionMultiplexer redis,
    ILogger<CacheTagInvalidator> logger) : IListingCacheInvalidator
{
    public async Task<long> InvalidateTagsAsync(
        IReadOnlyCollection<string> tags,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tags);
        cancellationToken.ThrowIfCancellationRequested();

        string[] distinctTags =
        [
            .. tags
                .Where(static t => !string.IsNullOrWhiteSpace(t))
                .Select(static t => t.Trim())
                .Distinct(StringComparer.Ordinal),
        ];

        if (distinctTags.Length == 0)
        {
            return 0;
        }

        IDatabase db = redis.GetDatabase();
        IBatch readBatch = db.CreateBatch();
        Task<RedisValue[]>[] memberTasks = new Task<RedisValue[]>[distinctTags.Length];

        for (int i = 0; i < distinctTags.Length; i++)
        {
            memberTasks[i] = readBatch.SetMembersAsync(distinctTags[i]);
        }

        readBatch.Execute();
        RedisValue[][] memberSets = await Task.WhenAll(memberTasks).WaitAsync(cancellationToken).ConfigureAwait(false);

        HashSet<string> entryKeys = new(StringComparer.Ordinal);
        foreach (RedisValue[] members in memberSets)
        {
            foreach (RedisValue member in members)
            {
                if (member.HasValue)
                {
                    entryKeys.Add(member.ToString());
                }
            }
        }

        List<RedisKey> keysToDelete = new(entryKeys.Count + distinctTags.Length);
        foreach (string entryKey in entryKeys)
        {
            keysToDelete.Add(entryKey);
        }

        foreach (string tag in distinctTags)
        {
            keysToDelete.Add(tag);
        }

        if (keysToDelete.Count > 0)
        {
            await db.KeyDeleteAsync([.. keysToDelete]).WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        long evictedCount = entryKeys.Count;
        SearchListingsTelemetry.CacheEvents.Add(
            evictedCount,
            new KeyValuePair<string, object?>("outcome", "invalidated"));
        SearchListingsTelemetry.CacheTagsInvalidated(logger, evictedCount, distinctTags.Length);
        return evictedCount;
    }

    public Task<long> InvalidateProductAsync(
        Guid productId,
        Guid storeId,
        Guid? categoryId,
        CancellationToken cancellationToken)
    {
        List<string> tags =
        [
            ListingCacheTags.AllListings,
            ListingCacheTags.ForProduct(productId),
            ListingCacheTags.ForStore(storeId)
        ];

        if (categoryId.HasValue && categoryId.Value != Guid.Empty)
        {
            tags.Add(ListingCacheTags.ForCategory(categoryId.Value));
        }

        return InvalidateTagsAsync(tags, cancellationToken);
    }
}

internal sealed class NoOpListingCacheInvalidator : IListingCacheInvalidator
{
    public Task<long> InvalidateTagsAsync(IReadOnlyCollection<string> tags, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(0L);
    }

    public Task<long> InvalidateProductAsync(
        Guid productId,
        Guid storeId,
        Guid? categoryId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(0L);
    }
}
