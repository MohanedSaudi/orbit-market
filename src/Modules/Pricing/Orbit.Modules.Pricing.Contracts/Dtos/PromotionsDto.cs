namespace Orbit.Modules.Pricing.Contracts.Dtos;

public sealed record PromotionRuleDto(
    string DiscountKind,
    decimal Percentage,
    long? AmountMinorUnits,
    long? MaxDiscountMinorUnits,
    long? MinimumBasketMinorUnits,
    int? BuyQuantity,
    int? GetQuantity,
    string CurrencyCode,
    string Funding,
    IReadOnlyList<Guid> TargetSkuIds);

public sealed record PromotionDto(
    Guid PromotionId,
    Guid StoreId,
    Guid? CampaignId,
    string Name,
    string Stage,
    string StackingGroup,
    int Priority,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    long? TotalBudgetMinorUnits,
    long SpentBudgetMinorUnits,
    string BudgetCurrencyCode,
    bool AllowsCouponStacking,
    bool IsActive,
    DateTimeOffset? ExpiredAt,
    PromotionRuleDto Rule,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record PlatformCampaignDto(
    Guid CampaignId,
    string Name,
    string? Description,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsActive,
    string Funding,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CouponDto(
    Guid CouponId,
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
    int UsedCount,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsStackable,
    bool AllowFlashSaleItems,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ExpirePromotionsResultDto(int ExpiredCount);
