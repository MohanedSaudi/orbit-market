using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.Abstractions;

internal interface IStockItemReadRepository
{
    Task<StockItemDto?> GetBySkuIdAsync(Guid skuId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockItemDto>> GetBySkuIdsAsync(
        IReadOnlyCollection<Guid> skuIds,
        CancellationToken cancellationToken);
}
