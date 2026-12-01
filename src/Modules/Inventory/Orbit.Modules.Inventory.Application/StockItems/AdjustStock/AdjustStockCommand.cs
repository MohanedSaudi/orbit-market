using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.StockItems.AdjustStock;

internal sealed record AdjustStockCommand(
    Guid StockItemId,
    Guid ActorUserId,
    bool IsAdmin,
    int Delta,
    string Reason,
    string? Reference) : ICommand<StockItemDto>;
