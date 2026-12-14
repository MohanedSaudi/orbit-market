namespace Orbit.Modules.Pricing.Contracts.Dtos;

public sealed record PriceCartLineRequestDto(
    Guid SkuId,
    int Quantity);

public sealed record PriceCartRequestDto(
    Guid? CartId,
    Guid? BuyerId,
    IReadOnlyList<PriceCartLineRequestDto> Lines,
    string? GovernorateCode = null,
    string? CouponCode = null);

public sealed record PriceSnapshotLineDto(
    Guid SkuId,
    Guid StoreId,
    string SkuCode,
    int Quantity,
    long UnitPriceMinorUnits,
    long GrossAmountMinorUnits,
    long DiscountAmountMinorUnits,
    long NetAmountMinorUnits,
    decimal TaxRate,
    long TaxAmountMinorUnits,
    decimal CommissionRate,
    string CurrencyCode,
    Guid CategoryId = default);

public sealed record VendorShippingBreakdownDto(
    Guid StoreId,
    long ShippingAmountMinorUnits,
    string CurrencyCode);

public sealed record AppliedPromotionDiscountDto(
    Guid PromotionId,
    Guid StoreId,
    string Name,
    long DiscountAmountMinorUnits,
    string CurrencyCode);

public sealed record PriceSnapshotDto(
    Guid SnapshotId,
    DateTimeOffset PricedAt,
    string CurrencyCode,
    IReadOnlyList<PriceSnapshotLineDto> Lines,
    IReadOnlyList<VendorShippingBreakdownDto> VendorShippings,
    long TotalGrossMinorUnits,
    long TotalDiscountMinorUnits,
    long TotalNetMinorUnits,
    long TotalTaxMinorUnits,
    long TotalShippingMinorUnits,
    long GrandTotalMinorUnits,
    Guid? AppliedCouponId = null,
    string? AppliedCouponCode = null,
    long AppliedCouponDiscountMinorUnits = 0,
    IReadOnlyList<AppliedPromotionDiscountDto>? AppliedPromotions = null);

public sealed record PriceCartResultDto(
    bool Succeeded,
    PriceSnapshotDto? Snapshot,
    string? ErrorCode,
    string? ErrorDescription,
    Guid? FailedSkuId,
    string? ErrorType = null);
