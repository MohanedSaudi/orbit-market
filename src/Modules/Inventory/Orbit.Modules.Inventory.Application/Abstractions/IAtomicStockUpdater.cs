using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.FlashSales;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Application.Abstractions;

internal sealed record AtomicStockLineRequest(SkuId SkuId, Quantity Quantity);

internal sealed record AtomicStockItemLine(
    StockItemId StockItemId,
    SkuId SkuId,
    Quantity Quantity,
    FlashSaleRuleId? FlashSaleRuleId = null,
    FlashSaleBucketId? FlashSaleBucketId = null,
    Guid? BuyerId = null);

internal sealed record ReservedStockItemSnapshot(
    StockItemId StockItemId,
    Guid StoreId,
    SkuId SkuId,
    int QuantityReserved,
    int OnHand,
    int ReservedAfter,
    int AvailableBefore,
    int AvailableAfter,
    int LowStockThreshold,
    FlashSaleRuleId? FlashSaleRuleId = null,
    FlashSaleBucketId? FlashSaleBucketId = null)
{
    public bool CrossedLowStockThreshold =>
        FlashSaleBucketId is null
        && AvailableBefore > LowStockThreshold
        && AvailableAfter <= LowStockThreshold;
}

internal sealed record AtomicReserveResult(
    bool Succeeded,
    IReadOnlyList<ReservedStockItemSnapshot> ReservedItems,
    Error? Error,
    SkuId? FailedSkuId,
    int RequestedQuantity,
    int AvailableQuantity)
{
    public static AtomicReserveResult Success(IReadOnlyList<ReservedStockItemSnapshot> reservedItems) =>
        new(
            Succeeded: true,
            ReservedItems: reservedItems,
            Error: null,
            FailedSkuId: null,
            RequestedQuantity: 0,
            AvailableQuantity: 0);

    public static AtomicReserveResult Failure(
        Error error,
        SkuId failedSkuId,
        int requestedQuantity,
        int availableQuantity) =>
        new(
            Succeeded: false,
            ReservedItems: [],
            Error: error,
            FailedSkuId: failedSkuId,
            RequestedQuantity: requestedQuantity,
            AvailableQuantity: availableQuantity);
}

internal interface IAtomicStockUpdater
{
    Task<AtomicReserveResult> TryReserveAsync(
        IReadOnlyCollection<AtomicStockLineRequest> lines,
        CancellationToken cancellationToken) =>
        TryReserveAsync(Guid.Empty, lines, cancellationToken);

    Task<AtomicReserveResult> TryReserveAsync(
        Guid buyerId,
        IReadOnlyCollection<AtomicStockLineRequest> lines,
        CancellationToken cancellationToken);

    Task<Result> TryCommitAsync(
        IReadOnlyCollection<AtomicStockItemLine> lines,
        CancellationToken cancellationToken);

    Task<Result> TryReleaseAsync(
        IReadOnlyCollection<AtomicStockItemLine> lines,
        CancellationToken cancellationToken);
}
