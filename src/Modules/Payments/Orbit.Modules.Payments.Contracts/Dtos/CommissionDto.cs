namespace Orbit.Modules.Payments.Contracts.Dtos;

public sealed record ResolveCommissionRateRequestDto(
    Guid VendorId,
    Guid CategoryId);

public sealed record ResolvedCommissionRateDto(
    Guid VendorId,
    Guid CategoryId,
    decimal EffectiveRate,
    decimal CategoryBaseRate,
    decimal TierReductionRate,
    decimal PlanReductionRate,
    decimal GlobalFloorRate,
    long MinItemFeeMinorUnits,
    string CurrencyCode);
