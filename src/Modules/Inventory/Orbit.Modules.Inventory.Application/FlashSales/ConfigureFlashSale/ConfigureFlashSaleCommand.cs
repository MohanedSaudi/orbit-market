using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.FlashSales.ConfigureFlashSale;

internal sealed record ConfigureFlashSaleCommand(
    Guid StockItemId,
    Guid ActorUserId,
    bool IsAdmin,
    int MaxPerBuyer,
    int TotalAllocated,
    int BucketCount,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt) : ICommand<FlashSaleRuleDto>;
