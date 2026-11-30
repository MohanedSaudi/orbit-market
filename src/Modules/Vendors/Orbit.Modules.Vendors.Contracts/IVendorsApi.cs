using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Contracts;

public interface IVendorsApi
{
    Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken);

    Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken);

    Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken);
}
