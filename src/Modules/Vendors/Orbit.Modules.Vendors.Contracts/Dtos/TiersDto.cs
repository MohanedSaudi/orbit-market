namespace Orbit.Modules.Vendors.Contracts.Dtos;

public sealed record RecalculateTiersResultDto(
    int EvaluatedCount,
    int UpgradedCount,
    int DowngradedCount,
    int WarnedCount,
    int SkippedCount);

public sealed record PlanSubscriptionDto(
    Guid StoreId,
    string Plan,
    long? MonthlyFeeMinorUnits,
    string? CurrencyCode,
    decimal CommissionReductionRate,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CurrentPeriodEndsAt);

public sealed record RollingMetricsSnapshotDto(
    DateTimeOffset WindowStart,
    DateTimeOffset WindowEnd,
    int WindowDays,
    int CompletedOrders,
    int CancelledOrders,
    int LateShipments,
    int FaultyReturns,
    decimal AverageRating,
    decimal CancellationRate,
    decimal LateShipmentRate,
    decimal FaultyReturnRate);

public sealed record TierThresholdDto(
    int MinCompletedOrders,
    decimal MinAverageRating,
    decimal MaxCancellationRate,
    decimal MaxLateShipmentRate,
    decimal MaxFaultyReturnRate,
    decimal CommissionReductionRate);

public sealed record TierGraceWarningDto(
    string PendingDowngradeTier,
    string QualifiedTier,
    DateTimeOffset GraceEndsAt,
    DateTimeOffset? WarningIssuedAt);

public sealed record CommissionBreakdownDto(
    decimal GlobalFloorRate,
    decimal CategoryBaseRate,
    decimal TierReductionRate,
    decimal PlanReductionRate,
    decimal EffectiveRate);

public sealed record VendorTierPlanDto(
    Guid StoreId,
    string CurrentTier,
    RollingMetricsSnapshotDto Metrics,
    TierThresholdDto SilverThresholds,
    TierThresholdDto GoldThresholds,
    TierGraceWarningDto? GraceWarning,
    PlanSubscriptionDto Subscription,
    CommissionBreakdownDto Commission,
    long ProMonthlyFeeMinorUnits,
    string ProCurrencyCode,
    decimal ProCommissionReductionRate);
