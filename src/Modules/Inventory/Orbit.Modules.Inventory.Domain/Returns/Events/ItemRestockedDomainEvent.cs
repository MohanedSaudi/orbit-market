using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.Returns.Events;

internal sealed record ItemRestockedDomainEvent : DomainEvent
{
    public ItemRestockedDomainEvent(
        InspectionResultId inspectionResultId,
        Guid subOrderId,
        Guid shipmentId,
        Guid storeId,
        StockItemId stockItemId,
        SkuId skuId,
        int quantity,
        int onHandAfter,
        int availableAfter,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        InspectionResultId = inspectionResultId;
        SubOrderId = subOrderId;
        ShipmentId = shipmentId;
        StoreId = storeId;
        StockItemId = stockItemId;
        SkuId = skuId;
        Quantity = quantity;
        OnHandAfter = onHandAfter;
        AvailableAfter = availableAfter;
    }

    public InspectionResultId InspectionResultId { get; }

    public Guid SubOrderId { get; }

    public Guid ShipmentId { get; }

    public Guid StoreId { get; }

    public StockItemId StockItemId { get; }

    public SkuId SkuId { get; }

    public int Quantity { get; }

    public int OnHandAfter { get; }

    public int AvailableAfter { get; }
}
