namespace Orbit.Modules.Inventory.Contracts.Dtos;

public sealed record StockItemDto(
    Guid StockItemId,
    Guid StoreId,
    Guid SkuId,
    Guid WarehouseId,
    string SkuCode,
    int OnHand,
    int Reserved,
    int Available,
    int LowStockThreshold,
    bool IsActive,
    DateTimeOffset UpdatedAt);

public sealed record LowStockItemDto(
    Guid StockItemId,
    Guid StoreId,
    Guid SkuId,
    string SkuCode,
    int Available,
    int LowStockThreshold);
