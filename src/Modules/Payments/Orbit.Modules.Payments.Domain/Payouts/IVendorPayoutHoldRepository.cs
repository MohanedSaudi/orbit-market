namespace Orbit.Modules.Payments.Domain.Payouts;

internal interface IVendorPayoutHoldRepository
{
    Task<VendorPayoutHold?> GetByVendorIdAsync(Guid vendorId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, VendorPayoutHold>> GetByVendorIdsAsync(
        IReadOnlyCollection<Guid> vendorIds,
        CancellationToken cancellationToken);

    Task<bool> IsPayoutHeldAsync(Guid vendorId, CancellationToken cancellationToken);

    Task AddAsync(VendorPayoutHold hold, CancellationToken cancellationToken);
}
