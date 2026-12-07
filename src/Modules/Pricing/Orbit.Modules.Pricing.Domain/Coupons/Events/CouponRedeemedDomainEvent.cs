using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Coupons.Events;

internal sealed record CouponRedeemedDomainEvent : DomainEvent
{
    public CouponRedeemedDomainEvent(
        CouponRedemptionId redemptionId,
        CouponId couponId,
        Guid storeId,
        string couponCode,
        Guid buyerId,
        Guid orderGroupId,
        Money discountAmount,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        RedemptionId = redemptionId;
        CouponId = couponId;
        StoreId = storeId;
        CouponCode = couponCode;
        BuyerId = buyerId;
        OrderGroupId = orderGroupId;
        DiscountAmount = discountAmount;
    }

    public CouponRedemptionId RedemptionId { get; }

    public CouponId CouponId { get; }

    public Guid StoreId { get; }

    public string CouponCode { get; }

    public Guid BuyerId { get; }

    public Guid OrderGroupId { get; }

    public Money DiscountAmount { get; }
}
