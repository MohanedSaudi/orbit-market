using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Presentation.Promotions;

public sealed record CreatePromotionRequest(
    Guid StoreId,
    string Name,
    string Stage,
    string StackingGroup,
    int Priority,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    long? TotalBudgetMinorUnits,
    string BudgetCurrencyCode,
    bool AllowsCouponStacking,
    PromotionRuleDto Rule);

public sealed record UpdatePromotionRequest(
    string Name,
    string Stage,
    string StackingGroup,
    int Priority,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    long? TotalBudgetMinorUnits,
    string BudgetCurrencyCode,
    bool AllowsCouponStacking,
    PromotionRuleDto Rule);

public sealed record CreatePlatformCampaignRequest(
    string Name,
    string? Description,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    string Funding = "Vendor");

public sealed record OptInPlatformCampaignRequest(
    Guid StoreId,
    string Name,
    string Stage,
    string StackingGroup,
    int Priority,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    long? TotalBudgetMinorUnits,
    string BudgetCurrencyCode,
    bool AllowsCouponStacking,
    PromotionRuleDto Rule);
