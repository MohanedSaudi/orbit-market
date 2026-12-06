namespace Orbit.Modules.Reporting.VendorDashboard;

internal sealed record VendorSalesTotals(
    int CompletedOrderCount,
    int CancelledOrderCount,
    long GrossSalesMinorUnits,
    long CancelledMinorUnits,
    long CommissionMinorUnits,
    long EscrowReleasedMinorUnits,
    long NetSalesMinorUnits);

internal sealed record VendorDailySalesPoint(
    DateOnly SaleDate,
    int CompletedOrderCount,
    int CancelledOrderCount,
    long GrossSalesMinorUnits,
    long CancelledMinorUnits,
    long CommissionMinorUnits,
    long EscrowReleasedMinorUnits,
    long NetSalesMinorUnits);

internal sealed record VendorPayoutForecast(
    string CurrencyCode,
    long AvailableForPayoutMinorUnits,
    long PendingEscrowMinorUnits,
    long ProjectedNextPayoutMinorUnits,
    DateTimeOffset BalanceAsOfUtc);

internal sealed record VendorDashboardResponse(
    Guid StoreId,
    string CurrencyCode,
    DateOnly FromDate,
    DateOnly ToDate,
    VendorSalesTotals TodaySales,
    VendorSalesTotals PeriodSales,
    IReadOnlyList<VendorDailySalesPoint> DailySales,
    VendorPayoutForecast PayoutForecast,
    DateTimeOffset AsOfUtc,
    int MaxStalenessSeconds,
    bool IsFresh);
