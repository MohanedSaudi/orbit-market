namespace Orbit.Modules.Pricing.Domain.Coupons;

internal interface ICouponRepository
{
    Task<Coupon?> GetByIdAsync(CouponId couponId, CancellationToken cancellationToken);

    Task<Coupon?> GetByCodeAsync(Guid storeId, string normalizedCode, CancellationToken cancellationToken);

    void Add(Coupon coupon);

    Task<CouponRedemption?> GetRedemptionByIdAsync(
        CouponRedemptionId redemptionId,
        CancellationToken cancellationToken);

    Task<CouponRedemption?> GetRedemptionByOrderGroupAsync(
        CouponId couponId,
        Guid orderGroupId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CouponRedemption>> GetActiveRedemptionsByOrderGroupAsync(
        Guid orderGroupId,
        Guid? storeId,
        CancellationToken cancellationToken);

    void AddRedemption(CouponRedemption redemption);
}
