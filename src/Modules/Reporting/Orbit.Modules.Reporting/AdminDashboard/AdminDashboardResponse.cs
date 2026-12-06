using Orbit.Modules.Reporting.Projections;

namespace Orbit.Modules.Reporting.AdminDashboard;

internal sealed record AdminGmvSummary(
    int OrderGroupCount,
    long PlacedGmvMinorUnits,
    long CapturedGmvMinorUnits,
    long RefundedMinorUnits,
    long NetGmvMinorUnits);

internal sealed record AdminFunnelSummary(
    int CheckoutsStarted,
    int OrderGroupsPlaced,
    int PaymentsCaptured,
    int OrdersCompleted,
    int OrdersCancelled,
    decimal CheckoutToOrderRate,
    decimal OrderToCaptureRate,
    decimal CheckoutToCompletedRate);

internal sealed record AdminTakeRateSummary(
    long CapturedGmvMinorUnits,
    long RefundedMinorUnits,
    long NetGmvMinorUnits,
    long CommissionMinorUnits,
    long EscrowReleasedMinorUnits,
    decimal GrossTakeRate,
    decimal NetTakeRate);

internal sealed record AdminDashboardResponse(
    DateOnly FromDate,
    DateOnly ToDate,
    string? CurrencyCode,
    AdminGmvSummary Gmv,
    AdminFunnelSummary Funnel,
    AdminTakeRateSummary TakeRate,
    IReadOnlyList<GmvRow> DailyGmv,
    IReadOnlyList<FunnelRow> DailyFunnel,
    IReadOnlyList<TakeRateRow> DailyTakeRate,
    DateTimeOffset AsOfUtc,
    int MaxStalenessSeconds,
    bool IsFresh);
