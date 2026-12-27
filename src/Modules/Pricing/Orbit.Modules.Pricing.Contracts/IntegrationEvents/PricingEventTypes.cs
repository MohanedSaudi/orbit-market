namespace Orbit.Modules.Pricing.Contracts.IntegrationEvents;

public static class PricingEventTypes
{
    public const string PriceChanged = "pricing.price-changed";
    public const string CouponRedeemed = "pricing.coupon-redeemed";
    public const string CouponRedemptionReverted = "pricing.coupon-redemption-reverted";
    public const string CouponExhausted = "pricing.coupon-exhausted";
    public const string PromotionExpired = "pricing.promotion-expired";
    public const string PromotionBudgetExhausted = "pricing.promotion-budget-exhausted";
}
