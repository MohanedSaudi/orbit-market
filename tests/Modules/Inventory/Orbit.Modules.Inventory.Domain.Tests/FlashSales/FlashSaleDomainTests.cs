using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.FlashSales;
using Orbit.Modules.Inventory.Domain.FlashSales.Events;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.Tests.FlashSales;

public sealed class FlashSaleDomainTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PurchaseLimit_Create_ValidatesRangeAndEvaluatesBuyerQuota()
    {
        Assert.Equal(FlashSaleErrors.InvalidPurchaseLimit, PurchaseLimit.Create(0).Error);
        Assert.Equal(FlashSaleErrors.InvalidPurchaseLimit, PurchaseLimit.Create(-1).Error);
        Assert.Equal(
            FlashSaleErrors.InvalidPurchaseLimit,
            PurchaseLimit.Create(PurchaseLimit.MaxAllowedPerBuyer + 1).Error);

        Result<PurchaseLimit> created = PurchaseLimit.Create(2);
        Assert.True(created.IsSuccess);
        PurchaseLimit limit = created.Value;
        Assert.Equal(2, limit.MaxPerBuyer);

        Assert.True(limit.CanReserve(alreadyReservedByBuyer: 0, Quantity.CreatePositive(2).Value));
        Assert.False(limit.CanReserve(alreadyReservedByBuyer: 0, Quantity.CreatePositive(3).Value));
        Assert.True(limit.CanReserve(alreadyReservedByBuyer: 1, Quantity.CreatePositive(1).Value));
        Assert.False(limit.CanReserve(alreadyReservedByBuyer: 1, Quantity.CreatePositive(2).Value));
        Assert.False(limit.CanReserve(alreadyReservedByBuyer: -1, Quantity.CreatePositive(1).Value));
    }

    [Fact]
    public void FlashSaleRule_Configure_ShardsStockEvenlyAcrossNBucketsAndRaisesDomainEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = StronglyTypedId.NewGuid(clock);
        StockItemId stockItemId = StockItemId.New(clock);
        SkuId skuId = SkuId.From(StronglyTypedId.NewGuid(clock));
        PurchaseLimit limit = PurchaseLimit.Create(2).Value;
        DateTimeOffset startsAt = BaseTime;
        DateTimeOffset endsAt = BaseTime.AddHours(2);

        Result<FlashSaleRule> result = FlashSaleRule.Configure(
            storeId,
            stockItemId,
            skuId,
            limit,
            Quantity.CreatePositive(100).Value,
            bucketCount: 16,
            startsAt,
            endsAt,
            clock);

        Assert.True(result.IsSuccess);
        FlashSaleRule rule = result.Value;

        Assert.Equal(storeId, rule.StoreId);
        Assert.Equal(stockItemId, rule.StockItemId);
        Assert.Equal(skuId, rule.SkuId);
        Assert.Equal(2, rule.PurchaseLimit.MaxPerBuyer);
        Assert.Equal(100, rule.TotalAllocated.Value);
        Assert.Equal(16, rule.BucketCount);
        Assert.True(rule.IsActive);
        Assert.Equal(16, rule.Buckets.Count);

        // 100 / 16 = 6 remainder 4 -> first 4 buckets get 7, remaining 12 buckets get 6
        FlashSaleBucket[] ordered = [.. rule.Buckets.OrderBy(static b => b.BucketIndex)];
        Assert.Equal(Enumerable.Range(0, 16), ordered.Select(static b => b.BucketIndex));
        Assert.Equal(100, ordered.Sum(static b => b.Allocated.Value));
        Assert.Equal(4, ordered.Count(static b => b.Allocated.Value == 7));
        Assert.Equal(12, ordered.Count(static b => b.Allocated.Value == 6));
        Assert.All(ordered, bucket =>
        {
            Assert.Equal(rule.Id, bucket.FlashSaleRuleId);
            Assert.Equal(skuId, bucket.SkuId);
            Assert.Equal(0, bucket.Reserved.Value);
            Assert.Equal(0, bucket.Committed.Value);
            Assert.Equal(bucket.Allocated.Value, bucket.Available.Value);
        });

        Assert.False(rule.IsActiveAt(startsAt.AddSeconds(-1)));
        Assert.True(rule.IsActiveAt(startsAt));
        Assert.True(rule.IsActiveAt(endsAt.AddSeconds(-1)));
        Assert.False(rule.IsActiveAt(endsAt));

        FlashSaleConfiguredDomainEvent configured = Assert.Single(
            rule.DomainEvents.OfType<FlashSaleConfiguredDomainEvent>());
        Assert.Equal(rule.Id, configured.FlashSaleRuleId);
        Assert.Equal(storeId, configured.StoreId);
        Assert.Equal(stockItemId, configured.StockItemId);
        Assert.Equal(skuId, configured.SkuId);
        Assert.Equal(2, configured.MaxPerBuyer);
        Assert.Equal(100, configured.TotalAllocated);
        Assert.Equal(16, configured.BucketCount);
        Assert.Equal(startsAt, configured.StartsAt);
        Assert.Equal(endsAt, configured.EndsAt);
    }

    [Fact]
    public void FlashSaleRule_Configure_RejectsInvalidArguments()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = StronglyTypedId.NewGuid(clock);
        StockItemId stockItemId = StockItemId.New(clock);
        SkuId skuId = SkuId.From(StronglyTypedId.NewGuid(clock));
        PurchaseLimit limit = PurchaseLimit.Create(2).Value;
        DateTimeOffset startsAt = BaseTime;
        DateTimeOffset endsAt = BaseTime.AddHours(1);

        Assert.Equal(
            FlashSaleErrors.InvalidStoreId,
            FlashSaleRule.Configure(Guid.Empty, stockItemId, skuId, limit, Quantity.CreatePositive(16).Value, 4, startsAt, endsAt, clock).Error);

        Assert.Equal(
            FlashSaleErrors.InvalidAllocation,
            FlashSaleRule.Configure(storeId, stockItemId, skuId, limit, Quantity.Zero, 4, startsAt, endsAt, clock).Error);

        Assert.Equal(
            FlashSaleErrors.InvalidBucketCount,
            FlashSaleRule.Configure(storeId, stockItemId, skuId, limit, Quantity.CreatePositive(16).Value, 0, startsAt, endsAt, clock).Error);

        Assert.Equal(
            FlashSaleErrors.InvalidBucketCount,
            FlashSaleRule.Configure(storeId, stockItemId, skuId, limit, Quantity.CreatePositive(100).Value, FlashSaleRule.MaxBucketCount + 1, startsAt, endsAt, clock).Error);

        Assert.Equal(
            FlashSaleErrors.InvalidAllocation,
            FlashSaleRule.Configure(storeId, stockItemId, skuId, limit, Quantity.CreatePositive(3).Value, 4, startsAt, endsAt, clock).Error);

        Assert.Equal(
            FlashSaleErrors.InvalidAllocation,
            FlashSaleRule.Configure(storeId, stockItemId, skuId, PurchaseLimit.Create(5).Value, Quantity.CreatePositive(4).Value, 1, startsAt, endsAt, clock).Error);

        Assert.Equal(
            FlashSaleErrors.InvalidWindow,
            FlashSaleRule.Configure(storeId, stockItemId, skuId, limit, Quantity.CreatePositive(16).Value, 4, startsAt, startsAt, clock).Error);

        Assert.Equal(
            FlashSaleErrors.InvalidWindow,
            FlashSaleRule.Configure(storeId, stockItemId, skuId, limit, Quantity.CreatePositive(16).Value, 4, endsAt, startsAt, clock).Error);
    }

    [Fact]
    public void FlashSaleBucket_ReserveCommitRelease_EnforcesNonNegativeInvariants()
    {
        FakeTimeProvider clock = new(BaseTime);
        FlashSaleRule rule = FlashSaleRule.Configure(
            StronglyTypedId.NewGuid(clock),
            StockItemId.New(clock),
            SkuId.From(StronglyTypedId.NewGuid(clock)),
            PurchaseLimit.Create(2).Value,
            Quantity.CreatePositive(10).Value,
            bucketCount: 2,
            BaseTime,
            BaseTime.AddHours(1),
            clock).Value;

        FlashSaleBucket bucket = rule.Buckets.First();
        Assert.Equal(5, bucket.Allocated.Value);
        Assert.Equal(5, bucket.Available.Value);

        Assert.True(bucket.Reserve(Quantity.CreatePositive(3).Value, clock).IsSuccess);
        Assert.Equal((5, 3, 0, 2), (bucket.Allocated.Value, bucket.Reserved.Value, bucket.Committed.Value, bucket.Available.Value));

        Assert.Equal(StockErrors.InsufficientStock, bucket.Reserve(Quantity.CreatePositive(3).Value, clock).Error);
        Assert.Equal(StockErrors.InvalidQuantity, bucket.Reserve(Quantity.Zero, clock).Error);

        Assert.True(bucket.Commit(Quantity.CreatePositive(2).Value, clock).IsSuccess);
        Assert.Equal((5, 1, 2, 2), (bucket.Allocated.Value, bucket.Reserved.Value, bucket.Committed.Value, bucket.Available.Value));

        Assert.Equal(StockErrors.InsufficientReservedStock, bucket.Commit(Quantity.CreatePositive(2).Value, clock).Error);
        Assert.Equal(StockErrors.InsufficientReservedStock, bucket.Release(Quantity.CreatePositive(2).Value, clock).Error);

        Assert.True(bucket.Release(Quantity.CreatePositive(1).Value, clock).IsSuccess);
        Assert.Equal((5, 0, 2, 3), (bucket.Allocated.Value, bucket.Reserved.Value, bucket.Committed.Value, bucket.Available.Value));

        rule.Deactivate(clock);
        Assert.False(rule.IsActive);
        Assert.False(rule.IsActiveAt(BaseTime.AddMinutes(5)));
    }
}
