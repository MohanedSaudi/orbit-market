using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Coupons;

internal sealed record CouponCap
{
    private CouponCap()
    {
        PerUserLimit = 1;
    }

    private CouponCap(int? globalCap, int perUserLimit)
    {
        GlobalCap = globalCap;
        PerUserLimit = perUserLimit;
    }

    public int? GlobalCap { get; private set; }

    public int PerUserLimit { get; private set; }

    public static Result<CouponCap> Create(int? globalCap, int perUserLimit = 1)
    {
        if (perUserLimit <= 0)
        {
            return CouponErrors.InvalidCap;
        }

        if (globalCap.HasValue && (globalCap.Value <= 0 || perUserLimit > globalCap.Value))
        {
            return CouponErrors.InvalidCap;
        }

        return Result.Success(new CouponCap(globalCap, perUserLimit));
    }
}
