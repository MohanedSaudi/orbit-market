using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Application.Abstractions;

namespace Orbit.Modules.Vendors.Infrastructure.Tiers;

internal sealed class DapperVendorTierPlanReadRepository(
    IDbConnectionFactory connectionFactory) : IVendorTierPlanReadRepository
{
    private const string GetByStoreIdSql = """
        SELECT s.id AS StoreId,
               vm.current_tier AS CurrentTier,
               vm.pending_downgrade_tier AS PendingDowngradeTier,
               vm.grace_warning_issued_at AS GraceWarningIssuedAt,
               vm.grace_ends_at AS GraceEndsAt,
               vm.latest_window_end AS WindowEnd,
               vm.latest_window_days AS WindowDays,
               vm.latest_completed_orders AS CompletedOrders,
               vm.latest_cancelled_orders AS CancelledOrders,
               vm.latest_late_shipments AS LateShipments,
               vm.latest_faulty_returns AS FaultyReturns,
               vm.latest_average_rating AS AverageRating,
               ps.plan AS Plan,
               ps.monthly_fee_minor_units AS MonthlyFeeMinorUnits,
               ps.monthly_fee_currency AS MonthlyFeeCurrency,
               ps.commission_reduction_rate AS PlanCommissionReductionRate,
               ps.started_at AS PlanStartedAt,
               ps.current_period_ends_at AS CurrentPeriodEndsAt
        FROM "vendors".stores s
        LEFT JOIN "vendors".vendor_metrics vm ON vm.store_id = s.id
        LEFT JOIN "vendors".plan_subscriptions ps ON ps.store_id = s.id
        WHERE s.id = @StoreId
        LIMIT 1;
        """;

    public async Task<VendorTierPlanState?> GetByStoreIdAsync(Guid storeId, CancellationToken cancellationToken)
    {
        if (storeId == Guid.Empty)
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        TierPlanRow? row = await connection.QuerySingleOrDefaultAsync<TierPlanRow>(
            new CommandDefinition(
                commandText: GetByStoreIdSql,
                parameters: new { StoreId = storeId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row is null
            ? null
            : new VendorTierPlanState(
                row.StoreId,
                row.CurrentTier,
                row.PendingDowngradeTier,
                row.GraceWarningIssuedAt,
                row.GraceEndsAt,
                row.WindowEnd,
                row.WindowDays,
                row.CompletedOrders,
                row.CancelledOrders,
                row.LateShipments,
                row.FaultyReturns,
                row.AverageRating,
                row.Plan,
                row.MonthlyFeeMinorUnits,
                row.MonthlyFeeCurrency,
                row.PlanCommissionReductionRate,
                row.PlanStartedAt,
                row.CurrentPeriodEndsAt);
    }

    private sealed class TierPlanRow
    {
        public Guid StoreId { get; init; }

        public string? CurrentTier { get; init; }

        public string? PendingDowngradeTier { get; init; }

        public DateTimeOffset? GraceWarningIssuedAt { get; init; }

        public DateTimeOffset? GraceEndsAt { get; init; }

        public DateTimeOffset? WindowEnd { get; init; }

        public int? WindowDays { get; init; }

        public int? CompletedOrders { get; init; }

        public int? CancelledOrders { get; init; }

        public int? LateShipments { get; init; }

        public int? FaultyReturns { get; init; }

        public decimal? AverageRating { get; init; }

        public string? Plan { get; init; }

        public long? MonthlyFeeMinorUnits { get; init; }

        public string? MonthlyFeeCurrency { get; init; }

        public decimal? PlanCommissionReductionRate { get; init; }

        public DateTimeOffset? PlanStartedAt { get; init; }

        public DateTimeOffset? CurrentPeriodEndsAt { get; init; }
    }
}
