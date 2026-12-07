namespace Orbit.Modules.Pricing.Domain.Coupons;

internal sealed class CouponUserUsage
{
    private CouponUserUsage()
    {
        CouponId = CouponId.From(Guid.Empty);
    }

    public CouponId CouponId { get; private set; }

    public Guid BuyerId { get; private set; }

    public int UsedCount { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }
}
