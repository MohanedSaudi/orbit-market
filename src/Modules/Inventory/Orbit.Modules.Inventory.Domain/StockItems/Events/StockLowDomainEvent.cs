using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.StockItems.Events;

internal sealed record StockLowDomainEvent : DomainEvent
{
    public StockLowDomainEvent(
        StockItemId stockItemId,
        Guid storeId,
        SkuId skuId,
        int available,
        int threshold,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        StockItemId = stockItemId;
        StoreId = storeId;
        SkuId = skuId;
        Available = available;
        Threshold = threshold;
    }

    public StockItemId StockItemId { get; }

    public Guid StoreId { get; }

    public SkuId SkuId { get; }

    public int Available { get; }

    public int Threshold { get; }
}
