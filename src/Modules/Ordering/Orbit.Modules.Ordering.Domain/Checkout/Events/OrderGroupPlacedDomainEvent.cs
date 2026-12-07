using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Domain.Checkout.Events;

internal sealed record OrderGroupPlacedDomainEvent : DomainEvent
{
    public OrderGroupPlacedDomainEvent(
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid? paymentIntentId,
        string? couponCode,
        Money grandTotal,
        IReadOnlyList<Guid> reservationIds,
        IReadOnlyList<SubOrderId> subOrderIds,
        TimeProvider timeProvider,
        Guid? appliedCouponId = null,
        long appliedCouponDiscountMinorUnits = 0,
        IReadOnlyList<CheckoutAppliedPromotion>? appliedPromotions = null)
        : base(timeProvider)
    {
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        PaymentIntentId = paymentIntentId;
        CouponCode = couponCode;
        GrandTotal = grandTotal;
        ReservationIds = reservationIds;
        SubOrderIds = subOrderIds;
        AppliedCouponId = appliedCouponId;
        AppliedCouponDiscountMinorUnits = appliedCouponDiscountMinorUnits;
        AppliedPromotions = appliedPromotions ?? [];
    }

    public OrderGroupId OrderGroupId { get; }

    public Guid BuyerId { get; }

    public Guid? PaymentIntentId { get; }

    public string? CouponCode { get; }

    public Money GrandTotal { get; }

    public IReadOnlyList<Guid> ReservationIds { get; }

    public IReadOnlyList<SubOrderId> SubOrderIds { get; }

    public Guid? AppliedCouponId { get; }

    public long AppliedCouponDiscountMinorUnits { get; }

    public IReadOnlyList<CheckoutAppliedPromotion> AppliedPromotions { get; }
}
