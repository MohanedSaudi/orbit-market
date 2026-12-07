using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Coupons;

internal static class CouponErrors
{
    public static readonly Error NotFound = Error.NotFound(
        "Pricing.Coupon.NotFound",
        "Coupon was not found.");

    public static readonly Error Inactive = Error.Validation(
        "Pricing.Coupon.Inactive",
        "Coupon is not active.");

    public static readonly Error NotInEffectiveWindow = Error.Validation(
        "Pricing.Coupon.NotInEffectiveWindow",
        "Coupon is outside its effective date window.");

    public static readonly Error Exhausted = Error.Conflict(
        "Pricing.Coupon.Exhausted",
        "Coupon global redemption cap has been reached.");

    public static readonly Error PerUserLimitReached = Error.Conflict(
        "Pricing.Coupon.PerUserLimitReached",
        "Buyer has reached the per-user redemption limit for this coupon.");

    public static readonly Error RedemptionAlreadyExists = Error.Conflict(
        "Pricing.Coupon.RedemptionAlreadyExists",
        "This coupon has already been redeemed for the order group.");

    public static readonly Error RedemptionNotFound = Error.NotFound(
        "Pricing.Coupon.RedemptionNotFound",
        "Coupon redemption was not found.");

    public static readonly Error AlreadyReverted = Error.Conflict(
        "Pricing.Coupon.AlreadyReverted",
        "Coupon redemption has already been reverted.");

    public static readonly Error InvalidCap = Error.Validation(
        "Pricing.Coupon.InvalidCap",
        "Coupon global cap and per-user limit must be positive, and per-user limit cannot exceed global cap.");

    public static readonly Error InvalidCode = Error.Validation(
        "Pricing.Coupon.InvalidCode",
        "Coupon code must be non-empty and at most 64 characters.");

    public static readonly Error InvalidCoupon = Error.Validation(
        "Pricing.Coupon.InvalidCoupon",
        "Coupon configuration is invalid.");

    public static readonly Error CurrencyMismatch = Error.Validation(
        "Pricing.Coupon.CurrencyMismatch",
        "Coupon monetary thresholds and discount amounts must share the same currency.");

    public static readonly Error InvalidRevertReason = Error.Validation(
        "Pricing.Coupon.InvalidRevertReason",
        "A non-empty reason is required to revert a coupon redemption.");

    public static readonly Error CounterRevertFailed = Error.Conflict(
        "Pricing.Coupon.CounterRevertFailed",
        "Unable to atomically decrement coupon usage counters.");

    public static readonly Error DuplicateCode = Error.Conflict(
        "Pricing.Coupon.DuplicateCode",
        "A coupon with this code already exists for the store.");

    public static readonly Error UnauthorizedStoreAction = Error.Forbidden(
        "Pricing.Coupon.UnauthorizedStoreAction",
        "Actor is not authorized to manage coupons for this store.");
}
