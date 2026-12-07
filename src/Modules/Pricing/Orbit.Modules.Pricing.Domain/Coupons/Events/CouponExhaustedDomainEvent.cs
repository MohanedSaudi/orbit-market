using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Coupons.Events;

internal sealed record CouponExhaustedDomainEvent : DomainEvent
{
    public CouponExhaustedDomainEvent(
        CouponId couponId,
        Guid storeId,
        string couponCode,
        int globalCap,
        int usedCount,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        CouponId = couponId;
        StoreId = storeId;
        CouponCode = couponCode;
        GlobalCap = globalCap;
        UsedCount = usedCount;
    }

    public CouponId CouponId { get; }

    public Guid StoreId { get; }

    public string CouponCode { get; }

    public int GlobalCap { get; }

    public int UsedCount { get; }
}
