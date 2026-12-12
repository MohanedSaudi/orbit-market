using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.FlashSales.Events;

internal sealed record FlashSaleConfiguredDomainEvent : DomainEvent
{
    public FlashSaleConfiguredDomainEvent(
        FlashSaleRuleId flashSaleRuleId,
        Guid storeId,
        StockItemId stockItemId,
        SkuId skuId,
        int maxPerBuyer,
        int totalAllocated,
        int bucketCount,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        FlashSaleRuleId = flashSaleRuleId;
        StoreId = storeId;
        StockItemId = stockItemId;
        SkuId = skuId;
        MaxPerBuyer = maxPerBuyer;
        TotalAllocated = totalAllocated;
        BucketCount = bucketCount;
        StartsAt = startsAt;
        EndsAt = endsAt;
    }

    public FlashSaleRuleId FlashSaleRuleId { get; }

    public Guid StoreId { get; }

    public StockItemId StockItemId { get; }

    public SkuId SkuId { get; }

    public int MaxPerBuyer { get; }

    public int TotalAllocated { get; }

    public int BucketCount { get; }

    public DateTimeOffset StartsAt { get; }

    public DateTimeOffset EndsAt { get; }
}
