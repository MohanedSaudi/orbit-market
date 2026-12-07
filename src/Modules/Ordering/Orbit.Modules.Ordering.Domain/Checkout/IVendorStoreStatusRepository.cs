namespace Orbit.Modules.Ordering.Domain.Checkout;

internal interface IVendorStoreStatusRepository
{
    Task<VendorStoreStatus?> GetByStoreIdAsync(Guid storeId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Guid>> GetSuspendedStoreIdsAsync(
        IReadOnlyCollection<Guid> storeIds,
        CancellationToken cancellationToken);

    Task AddAsync(VendorStoreStatus status, CancellationToken cancellationToken);
}
