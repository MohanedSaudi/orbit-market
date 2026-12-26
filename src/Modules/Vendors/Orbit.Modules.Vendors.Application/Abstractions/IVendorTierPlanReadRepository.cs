namespace Orbit.Modules.Vendors.Application.Abstractions;

internal sealed record VendorTierPlanState(
    Guid StoreId,
    string? CurrentTier,
    string? PendingDowngradeTier,
    DateTimeOffset? GraceWarningIssuedAt,
    DateTimeOffset? GraceEndsAt,
    DateTimeOffset? WindowEnd,
    int? WindowDays,
    int? CompletedOrders,
    int? CancelledOrders,
    int? LateShipments,
    int? FaultyReturns,
    decimal? AverageRating,
    string? Plan,
    long? MonthlyFeeMinorUnits,
    string? MonthlyFeeCurrency,
    decimal? PlanCommissionReductionRate,
    DateTimeOffset? PlanStartedAt,
    DateTimeOffset? CurrentPeriodEndsAt);

internal interface IVendorTierPlanReadRepository
{
    Task<VendorTierPlanState?> GetByStoreIdAsync(Guid storeId, CancellationToken cancellationToken);
}
