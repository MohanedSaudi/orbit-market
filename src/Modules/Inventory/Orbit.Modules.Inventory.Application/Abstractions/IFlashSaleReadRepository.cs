using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.Abstractions;

internal interface IFlashSaleReadRepository
{
    Task<FlashSaleRuleDto?> GetActiveBySkuIdAsync(
        Guid skuId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);
}
