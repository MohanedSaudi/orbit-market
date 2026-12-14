using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Domain.Tiers;

internal interface IVendorMetricsRepository
{
    Task<VendorMetrics?> GetByStoreIdAsync(StoreId storeId, CancellationToken cancellationToken);

    Task AddAsync(VendorMetrics metrics, CancellationToken cancellationToken);
}
