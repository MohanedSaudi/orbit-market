using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.StockItems.Events;

internal sealed record StockAdjustedDomainEvent : DomainEvent
{
    public StockAdjustedDomainEvent(
        StockItemId stockItemId,
        Guid storeId,
        SkuId skuId,
        int delta,
        int onHandAfter,
        int availableAfter,
        AdjustmentReason reason,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        StockItemId = stockItemId;
        StoreId = storeId;
        SkuId = skuId;
        Delta = delta;
        OnHandAfter = onHandAfter;
        AvailableAfter = availableAfter;
        Reason = reason;
    }

    public StockItemId StockItemId { get; }

    public Guid StoreId { get; }

    public SkuId SkuId { get; }

    public int Delta { get; }

    public int OnHandAfter { get; }

    public int AvailableAfter { get; }

    public AdjustmentReason Reason { get; }
}
