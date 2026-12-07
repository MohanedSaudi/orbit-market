using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Coupons.Events;

namespace Orbit.Modules.Pricing.Domain.Coupons;

internal enum CouponRedemptionStatus
{
    Redeemed = 0,
    Reverted = 1,
}

internal sealed class CouponRedemption : AggregateRoot<CouponRedemptionId>
{
    private CouponRedemption()
    {
        CouponId = CouponId.From(Guid.Empty);
        CouponCode = string.Empty;
        DiscountAmount = Money.Zero(Currency.Egp);
    }

    private CouponRedemption(
        CouponRedemptionId id,
        CouponId couponId,
        Guid storeId,
        string couponCode,
        Guid buyerId,
        Guid orderGroupId,
        Money discountAmount,
        DateTimeOffset redeemedAt)
        : base(id)
    {
        CouponId = couponId;
        StoreId = storeId;
        CouponCode = couponCode;
        BuyerId = buyerId;
        OrderGroupId = orderGroupId;
        DiscountAmount = discountAmount;
        Status = CouponRedemptionStatus.Redeemed;
        RedeemedAt = redeemedAt;
    }

    public CouponId CouponId { get; private set; }

    public Guid StoreId { get; private set; }

    public string CouponCode { get; private set; }

    public Guid BuyerId { get; private set; }

    public Guid OrderGroupId { get; private set; }

    public Money DiscountAmount { get; private set; }

    public CouponRedemptionStatus Status { get; private set; }

    public DateTimeOffset RedeemedAt { get; private set; }

    public DateTimeOffset? RevertedAt { get; private set; }

    public string? RevertReason { get; private set; }

    public static Result<CouponRedemption> Create(
        CouponId couponId,
        Guid storeId,
        string couponCode,
        Guid buyerId,
        Guid orderGroupId,
        Money discountAmount,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(couponId);
        ArgumentNullException.ThrowIfNull(discountAmount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (couponId.Value == Guid.Empty
            || storeId == Guid.Empty
            || string.IsNullOrWhiteSpace(couponCode)
            || buyerId == Guid.Empty
            || orderGroupId == Guid.Empty)
        {
            return CouponErrors.InvalidCoupon;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        CouponRedemption redemption = new(
            CouponRedemptionId.New(timeProvider),
            couponId,
            storeId,
            couponCode.Trim().ToUpperInvariant(),
            buyerId,
            orderGroupId,
            discountAmount,
            now);

        redemption.RaiseDomainEvent(new CouponRedeemedDomainEvent(
            redemption.Id,
            redemption.CouponId,
            redemption.StoreId,
            redemption.CouponCode,
            redemption.BuyerId,
            redemption.OrderGroupId,
            redemption.DiscountAmount,
            timeProvider));

        return Result.Success(redemption);
    }

    public Result Revert(string reason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status == CouponRedemptionStatus.Reverted)
        {
            return CouponErrors.AlreadyReverted;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return CouponErrors.InvalidRevertReason;
        }

        string trimmedReason = reason.Trim();
        if (trimmedReason.Length > 256)
        {
            trimmedReason = trimmedReason[..256];
        }

        Status = CouponRedemptionStatus.Reverted;
        RevertedAt = timeProvider.GetUtcNow();
        RevertReason = trimmedReason;

        RaiseDomainEvent(new CouponRedemptionRevertedDomainEvent(
            Id,
            CouponId,
            StoreId,
            CouponCode,
            BuyerId,
            OrderGroupId,
            DiscountAmount,
            trimmedReason,
            timeProvider));

        return Result.Success();
    }
}
