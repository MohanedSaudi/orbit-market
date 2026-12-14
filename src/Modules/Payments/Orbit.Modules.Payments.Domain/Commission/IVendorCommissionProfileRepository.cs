namespace Orbit.Modules.Payments.Domain.Commission;

internal interface IVendorCommissionProfileRepository
{
    Task<VendorCommissionProfile?> GetByVendorIdAsync(Guid vendorId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, VendorCommissionProfile>> GetByVendorIdsAsync(
        IReadOnlyCollection<Guid> vendorIds,
        CancellationToken cancellationToken);

    Task AddAsync(VendorCommissionProfile profile, CancellationToken cancellationToken);
}
