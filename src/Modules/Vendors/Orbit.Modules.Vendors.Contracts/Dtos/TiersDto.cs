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
