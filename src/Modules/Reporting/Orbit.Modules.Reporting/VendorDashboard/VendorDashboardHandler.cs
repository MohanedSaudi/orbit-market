using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Reporting.Projections;

namespace Orbit.Modules.Reporting.VendorDashboard;

internal sealed class VendorDashboardHandler(
    IDailyVendorSalesReader salesReader,
    IPaymentsApi paymentsApi,
    TimeProvider timeProvider,
    ILogger<VendorDashboardHandler> logger)
    : IQueryHandler<VendorDashboardRequest, VendorDashboardResponse>
{
    public async Task<Result<VendorDashboardResponse>> HandleAsync(
        VendorDashboardRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.vendor_dashboard");

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        string currencyCode = currencyResult.Value.Code;
        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        DateOnly todayUtc = DateOnly.FromDateTime(nowUtc.UtcDateTime);
        DateOnly fromDate = request.FromDate ?? todayUtc;
        DateOnly toDate = request.ToDate ?? fromDate;

        if (toDate < fromDate)
        {
            return Error.Validation("Reporting.InvalidDateRange", "ToDate must be on or after FromDate.");
        }

        if ((toDate.DayNumber - fromDate.DayNumber) > VendorDashboardValidator.MaxRangeDays)
        {
            return Error.Validation(
                "Reporting.DateRangeTooLarge",
                $"Date range cannot exceed {VendorDashboardValidator.MaxRangeDays} days.");
        }

        DateOnly queryFrom = fromDate < todayUtc ? fromDate : todayUtc;
        DateOnly queryTo = toDate > todayUtc ? toDate : todayUtc;

        ProjectionSnapshot<DailyVendorSalesRow> snapshot = await salesReader
            .GetByVendorAsync(request.StoreId, queryFrom, queryTo, cancellationToken)
            .ConfigureAwait(false);

        VendorBalanceDto? balance = await paymentsApi
            .GetVendorBalanceAsync(request.StoreId, currencyCode, cancellationToken)
            .ConfigureAwait(false);

        DailyVendorSalesRow[] currencyRows =
        [
            .. snapshot.Rows.Where(r => string.Equals(r.CurrencyCode, currencyCode, StringComparison.Ordinal)),
        ];

        DailyVendorSalesRow[] todayRows = [.. currencyRows.Where(r => r.SaleDate == todayUtc)];
        DailyVendorSalesRow[] periodRows = [.. currencyRows.Where(r => r.SaleDate >= fromDate && r.SaleDate <= toDate)];

        VendorSalesTotals todaySales = Aggregate(todayRows);
        VendorSalesTotals periodSales = Aggregate(periodRows);
        VendorDailySalesPoint[] dailyPoints =
        [
            .. periodRows.Select(r => new VendorDailySalesPoint(
                r.SaleDate,
                r.CompletedOrderCount,
                r.CancelledOrderCount,
                r.GrossSalesMinorUnits,
                r.CancelledMinorUnits,
                r.CommissionMinorUnits,
                r.EscrowReleasedMinorUnits,
                ComputeNetSales(r.GrossSalesMinorUnits, r.CancelledMinorUnits, r.CommissionMinorUnits))),
        ];

        DateTimeOffset balanceAsOfUtc = balance?.AsOfUtc ?? nowUtc;
        long available = balance?.AvailableMinorUnits ?? 0L;
        long escrowHeld = balance?.EscrowHeldMinorUnits ?? 0L;
        VendorPayoutForecast payoutForecast = new(
            currencyCode,
            available,
            escrowHeld,
            available + escrowHeld,
            balanceAsOfUtc);

        DateTimeOffset salesAsOfUtc = currencyRows.Length == 0
            ? nowUtc
            : currencyRows.Max(r => r.LastProjectedAt);
        DateTimeOffset effectiveAsOfUtc = salesAsOfUtc <= balanceAsOfUtc ? salesAsOfUtc : balanceAsOfUtc;
        bool isFresh = (nowUtc - effectiveAsOfUtc) <= ReportingFreshness.MaxAge;

        activity?.SetTag("orbit.reporting.store_id", request.StoreId);
        activity?.SetTag("orbit.reporting.currency", currencyCode);
        activity?.SetTag("orbit.reporting.is_fresh", isFresh);
        ReportingTelemetry.RecordQuery("vendor_dashboard", isFresh);
        ReportingTelemetry.VendorDashboardServed(logger, request.StoreId, currencyCode, effectiveAsOfUtc, isFresh);

        return Result.Success(new VendorDashboardResponse(
            request.StoreId,
            currencyCode,
            fromDate,
            toDate,
            todaySales,
            periodSales,
            dailyPoints,
            payoutForecast,
            effectiveAsOfUtc,
            (int)ReportingFreshness.MaxAge.TotalSeconds,
            isFresh));
    }

    private static VendorSalesTotals Aggregate(IReadOnlyList<DailyVendorSalesRow> rows)
    {
        int completed = 0;
        int cancelled = 0;
        long gross = 0;
        long cancelledMinor = 0;
        long commission = 0;
        long escrowReleased = 0;

        foreach (DailyVendorSalesRow row in rows)
        {
            completed += row.CompletedOrderCount;
            cancelled += row.CancelledOrderCount;
            gross += row.GrossSalesMinorUnits;
            cancelledMinor += row.CancelledMinorUnits;
            commission += row.CommissionMinorUnits;
            escrowReleased += row.EscrowReleasedMinorUnits;
        }

        return new VendorSalesTotals(
            completed,
            cancelled,
            gross,
            cancelledMinor,
            commission,
            escrowReleased,
            ComputeNetSales(gross, cancelledMinor, commission));
    }

    private static long ComputeNetSales(long gross, long cancelled, long commission)
        => gross - cancelled - commission;
}
