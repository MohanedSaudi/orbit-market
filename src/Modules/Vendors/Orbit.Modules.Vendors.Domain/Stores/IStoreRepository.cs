using Orbit.Modules.Vendors.Domain.Applications;

namespace Orbit.Modules.Vendors.Domain.Stores;

internal interface IStoreRepository
{
    Task<Store?> GetByIdAsync(StoreId id, CancellationToken cancellationToken);

    Task<Store?> GetByApplicationIdAsync(VendorApplicationId applicationId, CancellationToken cancellationToken);

    Task AddAsync(Store store, CancellationToken cancellationToken);
}
