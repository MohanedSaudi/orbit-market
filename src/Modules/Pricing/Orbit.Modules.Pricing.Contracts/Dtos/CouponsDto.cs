namespace Orbit.Modules.Pricing.Contracts.Dtos;

public sealed record RedeemCouponRequestDto(
    Guid CouponId,
    Guid BuyerId,
    Guid OrderGroupId,
    long DiscountAmountMinorUnits,
    string CurrencyCode);

public sealed record RedeemCouponResultDto(
    bool Succeeded,
    Guid? RedemptionId,
    int? UsedCountAfter,
    int? GlobalCap,
    bool Exhausted,
    string? ErrorCode,
    string? ErrorDescription);

public sealed record RevertCouponRedemptionRequestDto(
    Guid OrderGroupId,
    string Reason,
    Guid? StoreId = null,
    Guid? RedemptionId = null);

public sealed record RevertCouponRedemptionResultDto(
    int RevertedCouponCount,
    int RevertedPromotionBudgetCount);

public sealed record PromotionBudgetLineDto(
    Guid PromotionId,
    long AmountMinorUnits,
    string CurrencyCode);

public sealed record ReservePromotionBudgetsRequestDto(
    Guid OrderGroupId,
    Guid BuyerId,
    IReadOnlyList<PromotionBudgetLineDto> Lines);

public sealed record ReservePromotionBudgetsResultDto(
    bool Succeeded,
    IReadOnlyList<Guid> UsageIds,
    Guid? FailedPromotionId,
    string? ErrorCode,
    string? ErrorDescription);

public sealed record ReleasePromotionBudgetsRequestDto(
    Guid OrderGroupId,
    string Reason,
    Guid? StoreId = null);

public sealed record ReleasePromotionBudgetsResultDto(
    int RevertedPromotionBudgetCount);
