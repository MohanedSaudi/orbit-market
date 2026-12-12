using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.FlashSales;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Application.Abstractions;

internal sealed record ActiveFlashSaleRuleSnapshot(
    FlashSaleRuleId RuleId,
    Guid StoreId,
    StockItemId StockItemId,
    SkuId SkuId,
    int MaxPerBuyer,
    int BucketCount);

internal sealed record BucketReserveResult(
    bool Succeeded,
    FlashSaleBucketId? BucketId,
    int BucketIndex,
    int Allocated,
    int ReservedAfter,
    int Committed,
    Error? Error,
    int AvailableQuantity)
{
    public static BucketReserveResult Success(
        FlashSaleBucketId bucketId,
        int bucketIndex,
        int allocated,
        int reservedAfter,
        int committed) =>
        new(
            Succeeded: true,
            BucketId: bucketId,
            BucketIndex: bucketIndex,
            Allocated: allocated,
            ReservedAfter: reservedAfter,
            Committed: committed,
            Error: null,
            AvailableQuantity: Math.Max(0, allocated - reservedAfter - committed));

    public static BucketReserveResult Failure(Error error, int availableQuantity) =>
        new(
            Succeeded: false,
            BucketId: null,
            BucketIndex: -1,
            Allocated: 0,
            ReservedAfter: 0,
            Committed: 0,
            Error: error,
            AvailableQuantity: Math.Max(0, availableQuantity));
}

internal interface IBucketAllocator
{
    Task<ActiveFlashSaleRuleSnapshot?> FindActiveRuleAsync(
        SkuId skuId,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);

    Task<BucketReserveResult> TryReserveAsync(
        ActiveFlashSaleRuleSnapshot rule,
        Guid buyerId,
        Quantity quantity,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);

    Task<Result> TryCommitAsync(
        FlashSaleBucketId bucketId,
        Quantity quantity,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);

    Task<Result> TryReleaseAsync(
        FlashSaleRuleId ruleId,
        FlashSaleBucketId bucketId,
        Guid buyerId,
        Quantity quantity,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken);
}
