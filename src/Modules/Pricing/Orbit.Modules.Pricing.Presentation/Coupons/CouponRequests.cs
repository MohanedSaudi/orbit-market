namespace Orbit.Modules.Pricing.Presentation.Coupons;

public sealed record CreateCouponRequest(
    Guid StoreId,
    string Code,
    string DiscountKind,
    decimal Percentage,
    long? FixedAmountMinorUnits,
    long? MaxDiscountMinorUnits,
    long? MinimumBasketMinorUnits,
    string CurrencyCode,
    int? GlobalCap,
    int PerUserLimit,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsStackable = true,
    bool AllowFlashSaleItems = false);

public sealed record UpdateCouponRequest(
    decimal Percentage,
    long? FixedAmountMinorUnits,
    long? MaxDiscountMinorUnits,
    long? MinimumBasketMinorUnits,
    string CurrencyCode,
    int? GlobalCap,
    int PerUserLimit,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsStackable,
    bool AllowFlashSaleItems);
