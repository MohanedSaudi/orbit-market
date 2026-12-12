using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.FlashSales;

internal sealed class FlashSaleBucket : Entity<FlashSaleBucketId>
{
    private FlashSaleBucket()
    {
        FlashSaleRuleId = null!;
        SkuId = null!;
        Allocated = Quantity.Zero;
        Reserved = Quantity.Zero;
        Committed = Quantity.Zero;
    }

    private FlashSaleBucket(
        FlashSaleBucketId id,
        FlashSaleRuleId flashSaleRuleId,
        SkuId skuId,
        int bucketIndex,
        Quantity allocated,
        DateTimeOffset updatedAt)
        : base(id)
    {
        FlashSaleRuleId = flashSaleRuleId;
        SkuId = skuId;
        BucketIndex = bucketIndex;
        Allocated = allocated;
        Reserved = Quantity.Zero;
        Committed = Quantity.Zero;
        UpdatedAt = updatedAt;
    }

    public FlashSaleRuleId FlashSaleRuleId { get; private set; }

    public SkuId SkuId { get; private set; }

    public int BucketIndex { get; private set; }

    public Quantity Allocated { get; private set; }

    public Quantity Reserved { get; private set; }

    public Quantity Committed { get; private set; }

    public Quantity Available => Quantity.Create(Allocated.Value - Reserved.Value - Committed.Value).Value;

    public DateTimeOffset UpdatedAt { get; private set; }

    internal static FlashSaleBucket Create(
        FlashSaleRuleId flashSaleRuleId,
        SkuId skuId,
        int bucketIndex,
        Quantity allocated,
        TimeProvider timeProvider) =>
        new(
            FlashSaleBucketId.New(timeProvider),
            flashSaleRuleId,
            skuId,
            bucketIndex,
            allocated,
            timeProvider.GetUtcNow());

    public Result Reserve(Quantity quantity, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(quantity);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (quantity.IsZero)
        {
            return StockErrors.InvalidQuantity;
        }

        if (Available < quantity)
        {
            return StockErrors.InsufficientStock;
        }

        Reserved = Reserved.Add(quantity).Value;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result Commit(Quantity quantity, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(quantity);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (quantity.IsZero)
        {
            return StockErrors.InvalidQuantity;
        }

        if (Reserved < quantity)
        {
            return StockErrors.InsufficientReservedStock;
        }

        Reserved = Reserved.Subtract(quantity).Value;
        Committed = Committed.Add(quantity).Value;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public Result Release(Quantity quantity, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(quantity);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (quantity.IsZero)
        {
            return StockErrors.InvalidQuantity;
        }

        if (Reserved < quantity)
        {
            return StockErrors.InsufficientReservedStock;
        }

        Reserved = Reserved.Subtract(quantity).Value;
        UpdatedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }
}
