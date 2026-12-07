namespace Orbit.Modules.Payments.Domain.Payouts;

internal interface IVendorPayoutHoldRepository
{
    Task<VendorPayoutHold?> GetByVendorIdAsync(Guid vendorId, CancellationToken cancellationToken);

    Task<bool> IsPayoutHeldAsync(Guid vendorId, CancellationToken cancellationToken);

    Task AddAsync(VendorPayoutHold hold, CancellationToken cancellationToken);
}
