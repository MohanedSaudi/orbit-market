using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Coupons;

internal sealed record CouponId : StronglyTypedId
{
    private CouponId(Guid value)
        : base(value)
    {
    }

    public static CouponId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static CouponId From(Guid value) => new(value);
}

internal sealed record CouponRedemptionId : StronglyTypedId
{
    private CouponRedemptionId(Guid value)
        : base(value)
    {
    }

    public static CouponRedemptionId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static CouponRedemptionId From(Guid value) => new(value);
}
