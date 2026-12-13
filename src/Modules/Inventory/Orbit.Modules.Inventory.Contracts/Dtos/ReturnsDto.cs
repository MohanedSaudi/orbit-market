namespace Orbit.Modules.Inventory.Contracts.Dtos;

public sealed record InspectionResultDto(
    Guid InspectionResultId,
    Guid ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    string Status,
    Guid? StockItemId,
    Guid? SkuId,
    int? Quantity,
    string? Condition,
    string? Notes,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? InspectedAt);

public sealed record DamagedStockItemDto(
    Guid DamagedStockEntryId,
    Guid InspectionResultId,
    Guid StockItemId,
    Guid StoreId,
    Guid SkuId,
    Guid WarehouseId,
    Guid SubOrderId,
    Guid ShipmentId,
    int Quantity,
    string? Notes,
    Guid RecordedByUserId,
    DateTimeOffset RecordedAt);

public sealed record GetDamagedStockResponse(
    Guid StoreId,
    IReadOnlyList<DamagedStockItemDto> Items);
