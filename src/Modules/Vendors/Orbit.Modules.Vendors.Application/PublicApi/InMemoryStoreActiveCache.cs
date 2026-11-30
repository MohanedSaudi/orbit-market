using System.Collections.Concurrent;

using Microsoft.Extensions.Options;

using Orbit.Modules.Vendors.Application.Abstractions;

namespace Orbit.Modules.Vendors.Application.PublicApi;

internal sealed class VendorsCacheOptions
{
    public const string SectionName = "Vendors:Cache";

    public TimeSpan StoreActiveTtl { get; set; } = TimeSpan.FromSeconds(30);
}

internal sealed class InMemoryStoreActiveCache(
    TimeProvider timeProvider,
    IOptions<VendorsCacheOptions>? options = null) : IStoreActiveCache
{
    private readonly ConcurrentDictionary<Guid, CacheEntry> _entries = new();

    public bool TryGet(Guid storeId, out bool isActive)
    {
        if (storeId == Guid.Empty)
        {
            isActive = false;
            return false;
        }

        if (_entries.TryGetValue(storeId, out CacheEntry entry))
        {
            if (timeProvider.GetUtcNow() < entry.ExpiresAt)
            {
                isActive = entry.IsActive;
                return true;
            }

            _entries.TryRemove(new KeyValuePair<Guid, CacheEntry>(storeId, entry));
        }

        isActive = false;
        return false;
    }

    public void Set(Guid storeId, bool isActive)
    {
        if (storeId == Guid.Empty)
        {
            return;
        }

        TimeSpan ttl = options?.Value.StoreActiveTtl ?? TimeSpan.FromSeconds(30);
        if (ttl <= TimeSpan.Zero)
        {
            return;
        }

        DateTimeOffset expiresAt = timeProvider.GetUtcNow().Add(ttl);
        _entries[storeId] = new CacheEntry(isActive, expiresAt);
    }

    public void Invalidate(Guid storeId)
    {
        if (storeId != Guid.Empty)
        {
            _entries.TryRemove(storeId, out _);
        }
    }

    private readonly record struct CacheEntry(bool IsActive, DateTimeOffset ExpiresAt);
}
