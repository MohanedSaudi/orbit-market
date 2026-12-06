using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Reporting.Projections;
using Orbit.Modules.Reporting.VendorDashboard;

namespace Orbit.Modules.Reporting.AdminDashboard;

internal sealed class AdminDashboardHandler(
    IGmvReader gmvReader,
    IFunnelReader funnelReader,
    ITakeRateReader takeRateReader,
    TimeProvider timeProvider,
    ILogger<AdminDashboardHandler> logger)
    : IQueryHandler<AdminDashboardRequest, AdminDashboardResponse>
{
    public async Task<Result<AdminDashboardResponse>> HandleAsync(
        AdminDashboardRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.admin_dashboard");

        string? normalizedCurrency = null;
        if (!string.IsNullOrWhiteSpace(request.CurrencyCode))
        {
            Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
            if (currencyResult.IsFailure)
            {
                return currencyResult.Error;
            }

            normalizedCurrency = currencyResult.Value.Code;
        }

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

        ProjectionSnapshot<GmvRow> gmvSnapshot = await gmvReader
            .GetRangeAsync(fromDate, toDate, normalizedCurrency, cancellationToken)
            .ConfigureAwait(false);
        ProjectionSnapshot<FunnelRow> funnelSnapshot = await funnelReader
            .GetRangeAsync(fromDate, toDate, cancellationToken)
            .ConfigureAwait(false);
        ProjectionSnapshot<TakeRateRow> takeRateSnapshot = await takeRateReader
            .GetRangeAsync(fromDate, toDate, normalizedCurrency, cancellationToken)
            .ConfigureAwait(false);

        AdminGmvSummary gmv = AggregateGmv(gmvSnapshot.Rows);
        AdminFunnelSummary funnel = AggregateFunnel(funnelSnapshot.Rows);
        AdminTakeRateSummary takeRate = AggregateTakeRate(takeRateSnapshot.Rows);

        DateTimeOffset effectiveAsOfUtc = ResolveAggregateAsOf(gmvSnapshot, funnelSnapshot, takeRateSnapshot, nowUtc);
        bool isFresh = (nowUtc - effectiveAsOfUtc) <= ReportingFreshness.MaxAge;

        activity?.SetTag("orbit.reporting.currency", normalizedCurrency ?? "ALL");
        activity?.SetTag("orbit.reporting.is_fresh", isFresh);
        ReportingTelemetry.RecordQuery("admin_dashboard", isFresh);
        ReportingTelemetry.AdminDashboardServed(logger, fromDate, toDate, normalizedCurrency ?? "ALL", effectiveAsOfUtc, isFresh);

        return Result.Success(new AdminDashboardResponse(
            fromDate,
            toDate,
            normalizedCurrency,
            gmv,
            funnel,
            takeRate,
            gmvSnapshot.Rows,
            funnelSnapshot.Rows,
            takeRateSnapshot.Rows,
            effectiveAsOfUtc,
            (int)ReportingFreshness.MaxAge.TotalSeconds,
            isFresh));
    }

    private static DateTimeOffset ResolveAggregateAsOf(
        ProjectionSnapshot<GmvRow> gmv,
        ProjectionSnapshot<FunnelRow> funnel,
        ProjectionSnapshot<TakeRateRow> takeRate,
        DateTimeOffset nowUtc)
    {
        List<DateTimeOffset> populatedTimestamps = [];
        if (gmv.Rows.Count > 0)
        {
            populatedTimestamps.Add(gmv.AsOfUtc);
        }

        if (funnel.Rows.Count > 0)
        {
            populatedTimestamps.Add(funnel.AsOfUtc);
        }

        if (takeRate.Rows.Count > 0)
        {
            populatedTimestamps.Add(takeRate.AsOfUtc);
        }

        return populatedTimestamps.Count == 0 ? nowUtc : populatedTimestamps.Min();
    }

    private static AdminGmvSummary AggregateGmv(IReadOnlyList<GmvRow> rows)
    {
        int orderGroups = 0;
        long placed = 0;
        long captured = 0;
        long refunded = 0;

        foreach (GmvRow row in rows)
        {
            orderGroups += row.OrderGroupCount;
            placed += row.PlacedGmvMinorUnits;
            captured += row.CapturedGmvMinorUnits;
            refunded += row.RefundedMinorUnits;
        }

        return new AdminGmvSummary(orderGroups, placed, captured, refunded, captured - refunded);
    }

    private static AdminFunnelSummary AggregateFunnel(IReadOnlyList<FunnelRow> rows)
    {
        int checkouts = 0;
        int placed = 0;
        int captured = 0;
        int completed = 0;
        int cancelled = 0;

        foreach (FunnelRow row in rows)
        {
            checkouts += row.CheckoutsStarted;
            placed += row.OrderGroupsPlaced;
            captured += row.PaymentsCaptured;
            completed += row.OrdersCompleted;
            cancelled += row.OrdersCancelled;
        }

        return new AdminFunnelSummary(
            checkouts,
            placed,
            captured,
            completed,
            cancelled,
            checkouts > 0 ? (decimal)placed / checkouts : 0m,
            placed > 0 ? (decimal)captured / placed : 0m,
            checkouts > 0 ? (decimal)completed / checkouts : 0m);
    }

    private static AdminTakeRateSummary AggregateTakeRate(IReadOnlyList<TakeRateRow> rows)
    {
        long captured = 0;
        long refunded = 0;
        long commission = 0;
        long escrowReleased = 0;

        foreach (TakeRateRow row in rows)
        {
            captured += row.CapturedGmvMinorUnits;
            refunded += row.RefundedMinorUnits;
            commission += row.CommissionMinorUnits;
            escrowReleased += row.EscrowReleasedMinorUnits;
        }

        long net = captured - refunded;
        return new AdminTakeRateSummary(
            captured,
            refunded,
            net,
            commission,
            escrowReleased,
            captured > 0 ? (decimal)commission / captured : 0m,
            net > 0 ? (decimal)commission / net : 0m);
    }
}
