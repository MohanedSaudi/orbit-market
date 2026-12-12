using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.FlashSales.Events;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.FlashSales;

internal sealed class FlashSaleRule : AggregateRoot<FlashSaleRuleId>
{
    public const int DefaultBucketCount = 16;
    public const int MinBucketCount = 1;
    public const int MaxBucketCount = 64;

    private readonly List<FlashSaleBucket> _buckets = [];

    private FlashSaleRule()
    {
        StockItemId = null!;
        SkuId = null!;
        PurchaseLimit = null!;
        TotalAllocated = Quantity.Zero;
    }

    private FlashSaleRule(
        FlashSaleRuleId id,
        Guid storeId,
        StockItemId stockItemId,
        SkuId skuId,
        PurchaseLimit purchaseLimit,
        Quantity totalAllocated,
        int bucketCount,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        DateTimeOffset createdAt)
        : base(id)
    {
        StoreId = storeId;
        StockItemId = stockItemId;
        SkuId = skuId;
        PurchaseLimit = purchaseLimit;
        TotalAllocated = totalAllocated;
        BucketCount = bucketCount;
        StartsAt = startsAt;
        EndsAt = endsAt;
        IsActive = true;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid StoreId { get; private set; }

    public StockItemId StockItemId { get; private set; }

    public SkuId SkuId { get; private set; }

    public PurchaseLimit PurchaseLimit { get; private set; }

    public Quantity TotalAllocated { get; private set; }

    public int BucketCount { get; private set; }

    public DateTimeOffset StartsAt { get; private set; }

    public DateTimeOffset EndsAt { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<FlashSaleBucket> Buckets => _buckets.AsReadOnly();

    public static Result<FlashSaleRule> Configure(
        Guid storeId,
        StockItemId stockItemId,
        SkuId skuId,
        PurchaseLimit purchaseLimit,
        Quantity totalAllocated,
        int bucketCount,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(stockItemId);
        ArgumentNullException.ThrowIfNull(skuId);
        ArgumentNullException.ThrowIfNull(purchaseLimit);
        ArgumentNullException.ThrowIfNull(totalAllocated);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (storeId == Guid.Empty)
        {
            return FlashSaleErrors.InvalidStoreId;
        }

        if (bucketCount is < MinBucketCount or > MaxBucketCount)
        {
            return FlashSaleErrors.InvalidBucketCount;
        }

        if (totalAllocated.IsZero
            || totalAllocated.Value < bucketCount
            || totalAllocated.Value < purchaseLimit.MaxPerBuyer)
        {
            return FlashSaleErrors.InvalidAllocation;
        }

        DateTimeOffset utcStartsAt = startsAt.ToUniversalTime();
        DateTimeOffset utcEndsAt = endsAt.ToUniversalTime();
        if (utcEndsAt <= utcStartsAt)
        {
            return FlashSaleErrors.InvalidWindow;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        FlashSaleRule rule = new(
            FlashSaleRuleId.New(timeProvider),
            storeId,
            stockItemId,
            skuId,
            purchaseLimit,
            totalAllocated,
            bucketCount,
            utcStartsAt,
            utcEndsAt,
            now);

        int baseQuota = totalAllocated.Value / bucketCount;
        int remainder = totalAllocated.Value % bucketCount;
        for (int index = 0; index < bucketCount; index++)
        {
            int shardQuota = baseQuota + (index < remainder ? 1 : 0);
            rule._buckets.Add(FlashSaleBucket.Create(
                rule.Id,
                skuId,
                index,
                Quantity.CreatePositive(shardQuota).Value,
                timeProvider));
        }

        rule.RaiseDomainEvent(new FlashSaleConfiguredDomainEvent(
            rule.Id,
            rule.StoreId,
            rule.StockItemId,
            rule.SkuId,
            rule.PurchaseLimit.MaxPerBuyer,
            rule.TotalAllocated.Value,
            rule.BucketCount,
            rule.StartsAt,
            rule.EndsAt,
            timeProvider));

        return Result.Success(rule);
    }

    public bool IsActiveAt(DateTimeOffset utcNow) =>
        IsActive && utcNow >= StartsAt && utcNow < EndsAt;

    public void Deactivate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        IsActive = false;
        UpdatedAt = timeProvider.GetUtcNow();
    }
}
