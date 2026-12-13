using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.Returns.InspectReturnedItem;

internal sealed record InspectReturnedItemCommand(
    Guid SubOrderId,
    Guid StockItemId,
    int Quantity,
    string Condition,
    string? Notes,
    Guid ActorUserId,
    bool IsAdmin) : ICommand<InspectionResultDto>;
