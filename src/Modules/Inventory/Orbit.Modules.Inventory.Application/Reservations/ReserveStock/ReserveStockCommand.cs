using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.Reservations.ReserveStock;

internal sealed record ReserveStockCommand(
    Guid OrderGroupId,
    Guid BuyerId,
    IReadOnlyList<ReserveStockLineRequestDto> Lines) : ICommand<ReserveStockResultDto>;
