using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.Abstractions;

internal interface IDamagedStockReadRepository
{
    Task<IReadOnlyList<DamagedStockItemDto>> ListByStoreAsync(
        Guid storeId,
        int limit,
        CancellationToken cancellationToken);
}
