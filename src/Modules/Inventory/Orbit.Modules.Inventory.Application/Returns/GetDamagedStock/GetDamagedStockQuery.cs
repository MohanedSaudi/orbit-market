using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Application.Returns.GetDamagedStock;

internal sealed record GetDamagedStockQuery(
    Guid StoreId,
    Guid ActorUserId,
    bool IsAdmin,
    int Limit = 50) : IQuery<GetDamagedStockResponse>;
