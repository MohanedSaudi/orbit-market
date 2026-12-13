using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.Returns;

/// <summary>
/// Immutable write-off bucket entry for returned units marked damaged.
/// Units recorded here never transition back to sellable stock.
/// </summary>
internal sealed class DamagedStockEntry : Entity<DamagedStockEntryId>
{
    private DamagedStockEntry()
    {
        InspectionResultId = null!;
        StockItemId = null!;
        SkuId = null!;
        WarehouseId = null!;
        Quantity = Quantity.Zero;
    }

    private DamagedStockEntry(
        DamagedStockEntryId id,
        InspectionResultId inspectionResultId,
        StockItemId stockItemId,
        Guid storeId,
        SkuId skuId,
        WarehouseId warehouseId,
        Guid subOrderId,
        Guid shipmentId,
        Quantity quantity,
        string? notes,
        Guid recordedByUserId,
        DateTimeOffset recordedAt)
        : base(id)
    {
        InspectionResultId = inspectionResultId;
        StockItemId = stockItemId;
        StoreId = storeId;
        SkuId = skuId;
        WarehouseId = warehouseId;
        SubOrderId = subOrderId;
        ShipmentId = shipmentId;
        Quantity = quantity;
        Notes = notes;
        RecordedByUserId = recordedByUserId;
        RecordedAt = recordedAt;
    }

    public InspectionResultId InspectionResultId { get; private set; }

    public StockItemId StockItemId { get; private set; }

    public Guid StoreId { get; private set; }

    public SkuId SkuId { get; private set; }

    public WarehouseId WarehouseId { get; private set; }

    public Guid SubOrderId { get; private set; }

    public Guid ShipmentId { get; private set; }

    public Quantity Quantity { get; private set; }

    public string? Notes { get; private set; }

    public Guid RecordedByUserId { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    internal static DamagedStockEntry Create(
        InspectionResultId inspectionResultId,
        StockItemId stockItemId,
        Guid storeId,
        SkuId skuId,
        WarehouseId warehouseId,
        Guid subOrderId,
        Guid shipmentId,
        Quantity quantity,
        string? notes,
        Guid recordedByUserId,
        TimeProvider timeProvider) =>
        new(
            DamagedStockEntryId.New(timeProvider),
            inspectionResultId,
            stockItemId,
            storeId,
            skuId,
            warehouseId,
            subOrderId,
            shipmentId,
            quantity,
            notes,
            recordedByUserId,
            timeProvider.GetUtcNow());
}
