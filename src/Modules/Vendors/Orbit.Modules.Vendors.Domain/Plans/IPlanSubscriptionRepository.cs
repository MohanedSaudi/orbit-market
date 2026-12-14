using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Domain.Plans;

internal interface IPlanSubscriptionRepository
{
    Task<PlanSubscription?> GetByStoreIdAsync(StoreId storeId, CancellationToken cancellationToken);

    Task AddAsync(PlanSubscription subscription, CancellationToken cancellationToken);
}
