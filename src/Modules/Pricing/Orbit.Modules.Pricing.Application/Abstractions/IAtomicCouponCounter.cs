using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Application.Abstractions;

internal sealed record AtomicCouponRedeemResult(
    bool Succeeded,
    CouponId? CouponId,
    Guid StoreId,
    string? CouponCode,
    int UsedCountAfter,
    int? GlobalCap,
    int PerUserUsedCountAfter,
    Error? Error)
{
    public bool JustExhausted => Succeeded && GlobalCap.HasValue && UsedCountAfter == GlobalCap.Value;

    public static AtomicCouponRedeemResult Success(
        CouponId couponId,
        Guid storeId,
        string couponCode,
        int usedCountAfter,
        int? globalCap,
        int perUserUsedCountAfter) =>
        new(
            Succeeded: true,
            CouponId: couponId,
            StoreId: storeId,
            CouponCode: couponCode,
            UsedCountAfter: usedCountAfter,
            GlobalCap: globalCap,
            PerUserUsedCountAfter: perUserUsedCountAfter,
            Error: null);

    public static AtomicCouponRedeemResult Failure(Error error) =>
        new(
            Succeeded: false,
            CouponId: null,
            StoreId: Guid.Empty,
            CouponCode: null,
            UsedCountAfter: 0,
            GlobalCap: null,
            PerUserUsedCountAfter: 0,
            Error: error);
}

internal sealed record AtomicPromotionBudgetRequest(
    PromotionId PromotionId,
    Money Amount);

internal sealed record ReservedPromotionBudgetSnapshot(
    PromotionId PromotionId,
    Guid StoreId,
    Money AmountReserved,
    long SpentMinorUnitsAfter,
    long? TotalBudgetMinorUnits)
{
    public bool JustExhausted =>
        TotalBudgetMinorUnits.HasValue && SpentMinorUnitsAfter == TotalBudgetMinorUnits.Value;
}

internal sealed record AtomicPromotionBudgetReserveResult(
    bool Succeeded,
    IReadOnlyList<ReservedPromotionBudgetSnapshot> Reserved,
    PromotionId? FailedPromotionId,
    Error? Error)
{
    public static AtomicPromotionBudgetReserveResult Success(
        IReadOnlyList<ReservedPromotionBudgetSnapshot> reserved) =>
        new(Succeeded: true, Reserved: reserved, FailedPromotionId: null, Error: null);

    public static AtomicPromotionBudgetReserveResult Failure(PromotionId failedPromotionId, Error error) =>
        new(Succeeded: false, Reserved: [], FailedPromotionId: failedPromotionId, Error: error);
}

internal interface IAtomicCouponCounter
{
    Task<AtomicCouponRedeemResult> TryRedeemCouponAsync(
        CouponId couponId,
        Guid buyerId,
        CancellationToken cancellationToken);

    Task<Result> TryRevertCouponAsync(
        CouponId couponId,
        Guid buyerId,
        CancellationToken cancellationToken);

    Task<AtomicPromotionBudgetReserveResult> TryReservePromotionBudgetsAsync(
        IReadOnlyCollection<AtomicPromotionBudgetRequest> lines,
        CancellationToken cancellationToken);

    Task<Result> TryRevertPromotionBudgetsAsync(
        IReadOnlyCollection<AtomicPromotionBudgetRequest> lines,
        CancellationToken cancellationToken);
}
