using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.Returns.Events;

internal sealed record ItemMarkedDamagedDomainEvent : DomainEvent
{
    public ItemMarkedDamagedDomainEvent(
        InspectionResultId inspectionResultId,
        DamagedStockEntryId damagedStockEntryId,
        Guid subOrderId,
        Guid shipmentId,
        Guid storeId,
        StockItemId stockItemId,
        SkuId skuId,
        int quantity,
        string? notes,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        InspectionResultId = inspectionResultId;
        DamagedStockEntryId = damagedStockEntryId;
        SubOrderId = subOrderId;
        ShipmentId = shipmentId;
        StoreId = storeId;
        StockItemId = stockItemId;
        SkuId = skuId;
        Quantity = quantity;
        Notes = notes;
    }

    public InspectionResultId InspectionResultId { get; }

    public DamagedStockEntryId DamagedStockEntryId { get; }

    public Guid SubOrderId { get; }

    public Guid ShipmentId { get; }

    public Guid StoreId { get; }

    public StockItemId StockItemId { get; }

    public SkuId SkuId { get; }

    public int Quantity { get; }

    public string? Notes { get; }
}
