using System.Globalization;

namespace Orbit.Modules.Reporting.Projections;

internal interface IDailyVendorSalesReader
{
    Task<ProjectionSnapshot<DailyVendorSalesRow>> GetByVendorAsync(
        Guid vendorId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken);
}

internal interface IFunnelReader
{
    Task<ProjectionSnapshot<FunnelRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken);
}

internal interface IGmvReader
{
    Task<ProjectionSnapshot<GmvRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        string? currencyCode,
        CancellationToken cancellationToken);
}

internal interface ITakeRateReader
{
    Task<ProjectionSnapshot<TakeRateRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        string? currencyCode,
        CancellationToken cancellationToken);
}

internal static class ReportingFreshness
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(60);

    public static string FormatDate(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string FormatUtcDate(DateTimeOffset occurredAt) =>
        DateOnly.FromDateTime(occurredAt.UtcDateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateOnly ParseDate(string isoDate) =>
        DateOnly.ParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string NormalizeCurrency(string currencyCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currencyCode);
        return currencyCode.Trim().ToUpperInvariant();
    }
}

internal sealed record ProjectionSnapshot<TRow>(
    IReadOnlyList<TRow> Rows,
    DateTimeOffset AsOfUtc,
    TimeSpan MaxStaleness,
    bool IsFresh)
{
    public static ProjectionSnapshot<TRow> Create(
        IReadOnlyList<TRow> rows,
        Func<TRow, DateTimeOffset> projectedAtSelector,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(projectedAtSelector);

        DateTimeOffset asOfUtc = rows.Count == 0
            ? nowUtc
            : rows.Max(projectedAtSelector);

        bool isFresh = (nowUtc - asOfUtc) <= ReportingFreshness.MaxAge;
        return new ProjectionSnapshot<TRow>(rows, asOfUtc, ReportingFreshness.MaxAge, isFresh);
    }
}

internal sealed record DailyVendorSalesRow(
    DateOnly SaleDate,
    Guid VendorId,
    string CurrencyCode,
    int CompletedOrderCount,
    int CancelledOrderCount,
    long GrossSalesMinorUnits,
    long CancelledMinorUnits,
    long CommissionMinorUnits,
    long EscrowReleasedMinorUnits,
    DateTimeOffset LastProjectedAt);

internal sealed record FunnelRow(
    DateOnly MetricDate,
    int CheckoutsStarted,
    int OrderGroupsPlaced,
    int PaymentsCaptured,
    int OrdersCompleted,
    int OrdersCancelled,
    DateTimeOffset LastProjectedAt)
{
    public decimal CheckoutToOrderRate =>
        CheckoutsStarted > 0 ? (decimal)OrderGroupsPlaced / CheckoutsStarted : 0m;

    public decimal OrderToCaptureRate =>
        OrderGroupsPlaced > 0 ? (decimal)PaymentsCaptured / OrderGroupsPlaced : 0m;

    public decimal CheckoutToCompletedRate =>
        CheckoutsStarted > 0 ? (decimal)OrdersCompleted / CheckoutsStarted : 0m;
}

internal sealed record GmvRow(
    DateOnly MetricDate,
    string CurrencyCode,
    int OrderGroupCount,
    long PlacedGmvMinorUnits,
    long CapturedGmvMinorUnits,
    long RefundedMinorUnits,
    DateTimeOffset LastProjectedAt)
{
    public long NetGmvMinorUnits => CapturedGmvMinorUnits - RefundedMinorUnits;
}

internal sealed record TakeRateRow(
    DateOnly MetricDate,
    string CurrencyCode,
    long CapturedGmvMinorUnits,
    long RefundedMinorUnits,
    long CommissionMinorUnits,
    long EscrowReleasedMinorUnits,
    DateTimeOffset LastProjectedAt)
{
    public long NetGmvMinorUnits => CapturedGmvMinorUnits - RefundedMinorUnits;

    public decimal GrossTakeRate =>
        CapturedGmvMinorUnits > 0 ? (decimal)CommissionMinorUnits / CapturedGmvMinorUnits : 0m;

    public decimal NetTakeRate =>
        NetGmvMinorUnits > 0 ? (decimal)CommissionMinorUnits / NetGmvMinorUnits : 0m;
}
