using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Application.PublicApi;

internal sealed class VendorsApi(
    IStoreReadRepository storeReadRepository,
    IStoreActiveCache storeActiveCache,
    ILogger<VendorsApi> logger) : IVendorsApi
{
    public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) =>
        storeReadRepository.GetByIdAsync(storeId, cancellationToken);

    public async Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken)
    {
        if (storeId == Guid.Empty)
        {
            return false;
        }

        using Activity? activity = VendorsTelemetry.ActivitySource.StartActivity("vendors.api.is_store_active");
        activity?.SetTag("orbit.vendors.store_id", storeId);

        if (storeActiveCache.TryGet(storeId, out bool cachedActive))
        {
            activity?.SetTag("orbit.cache.hit", true);
            VendorsTelemetry.StoreActiveCacheLookups.Add(1, new KeyValuePair<string, object?>("outcome", "hit"));
            VendorsLog.StoreActiveCacheHit(logger, storeId, cachedActive);
            return cachedActive;
        }

        bool isActive = await storeReadRepository
            .IsStoreActiveAsync(storeId, cancellationToken)
            .ConfigureAwait(false);

        storeActiveCache.Set(storeId, isActive);
        activity?.SetTag("orbit.cache.hit", false);
        VendorsTelemetry.StoreActiveCacheLookups.Add(1, new KeyValuePair<string, object?>("outcome", "miss"));
        VendorsLog.StoreActiveCacheMiss(logger, storeId, isActive);
        return isActive;
    }

    public async Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken)
    {
        if (storeId == Guid.Empty || userId == Guid.Empty)
        {
            return false;
        }

        if (!await IsStoreActiveAsync(storeId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        return await storeReadRepository
            .IsStoreMemberAsync(storeId, userId, cancellationToken)
            .ConfigureAwait(false);
    }
}
