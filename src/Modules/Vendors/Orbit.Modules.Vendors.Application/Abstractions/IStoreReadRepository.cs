using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Application.Abstractions;

internal interface IStoreReadRepository
{
    Task<StoreDto?> GetByIdAsync(Guid storeId, CancellationToken cancellationToken);

    Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken);

    Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken);
}
