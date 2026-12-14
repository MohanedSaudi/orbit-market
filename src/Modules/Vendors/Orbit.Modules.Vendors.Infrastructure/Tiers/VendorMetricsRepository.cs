using System.Data;
using System.Data.Common;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Orbit.Modules.Vendors.Application.Tiers;
using Orbit.Modules.Vendors.Domain.Plans;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Domain.Tiers;
using Orbit.Modules.Vendors.Infrastructure.Persistence;

namespace Orbit.Modules.Vendors.Infrastructure.Tiers;

internal sealed class VendorMetricsRepository(VendorsDbContext dbContext) : IVendorMetricsRepository
{
    public Task<VendorMetrics?> GetByStoreIdAsync(StoreId storeId, CancellationToken cancellationToken) =>
        dbContext.VendorMetrics.FirstOrDefaultAsync(m => m.Id == storeId, cancellationToken);

    public async Task AddAsync(VendorMetrics metrics, CancellationToken cancellationToken) =>
        await dbContext.VendorMetrics.AddAsync(metrics, cancellationToken).ConfigureAwait(false);
}

internal sealed class PlanSubscriptionRepository(VendorsDbContext dbContext) : IPlanSubscriptionRepository
{
    public Task<PlanSubscription?> GetByStoreIdAsync(StoreId storeId, CancellationToken cancellationToken) =>
        dbContext.PlanSubscriptions.FirstOrDefaultAsync(p => p.Id == storeId, cancellationToken);

    public async Task AddAsync(PlanSubscription subscription, CancellationToken cancellationToken) =>
        await dbContext.PlanSubscriptions.AddAsync(subscription, cancellationToken).ConfigureAwait(false);
}

internal sealed class VendorMetricEventStore(VendorsDbContext dbContext) : IVendorMetricEventStore
{
    private const string InsertMetricEventSql = """
        INSERT INTO vendors.vendor_metric_events (event_id, store_id, kind, occurred_at, sub_order_id, rating)
        VALUES (@EventId, @StoreId, @Kind, @OccurredAt, @SubOrderId, @Rating)
        ON CONFLICT (event_id) DO NOTHING;
        """;

    private const string PendingStoreIdsSql = """
        SELECT s.id
        FROM vendors.stores s
        LEFT JOIN vendors.vendor_metrics vm ON vm.store_id = s.id
        WHERE s.status = 'Active'
          AND (vm.last_evaluated_at IS NULL OR vm.last_evaluated_at < @MonthStartUtc)
        ORDER BY s.id ASC
        LIMIT @BatchSize;
        """;

    private const string RollingMetricsSql = """
        SELECT
            store_id AS StoreId,
            COUNT(*) FILTER (WHERE kind = 'OrderCompleted')::int AS CompletedOrders,
            COUNT(*) FILTER (WHERE kind = 'LineCancelled')::int AS CancelledOrders,
            COUNT(DISTINCT COALESCE(sub_order_id, event_id)) FILTER (WHERE kind IN ('ReturnCompleted', 'ItemMarkedDamaged'))::int AS FaultyReturns,
            COALESCE(ROUND(AVG(rating)::numeric, 4), 0) AS AverageRating
        FROM vendors.vendor_metric_events
        WHERE store_id = ANY(@StoreIds)
          AND occurred_at > @WindowStartUtc
          AND occurred_at <= @WindowEndUtc
        GROUP BY store_id;
        """;

    public async Task<bool> RecordAsync(VendorMetricEvent metricEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metricEvent);
        (DbConnection connection, DbTransaction? transaction) = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        int affected = await connection.ExecuteAsync(new CommandDefinition(
            InsertMetricEventSql,
            new
            {
                metricEvent.EventId,
                StoreId = metricEvent.StoreId.Value,
                Kind = metricEvent.Kind.ToString(),
                OccurredAt = metricEvent.OccurredAt.ToUniversalTime(),
                metricEvent.SubOrderId,
                metricEvent.Rating,
            },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return affected > 0;
    }

    public async Task<IReadOnlyList<StoreId>> GetPendingEvaluationStoreIdsAsync(
        DateTimeOffset monthStartUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        (DbConnection connection, DbTransaction? transaction) = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        IEnumerable<Guid> rows = await connection.QueryAsync<Guid>(new CommandDefinition(
            PendingStoreIdsSql,
            new { MonthStartUtc = monthStartUtc.ToUniversalTime(), BatchSize = batchSize },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows.Select(StoreId.From)];
    }

    public async Task<IReadOnlyDictionary<StoreId, RollingMetricCounts>> GetRollingMetricsAsync(
        IReadOnlyCollection<StoreId> storeIds,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        CancellationToken cancellationToken)
    {
        if (storeIds.Count == 0)
        {
            return new Dictionary<StoreId, RollingMetricCounts>();
        }

        (DbConnection connection, DbTransaction? transaction) = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        Guid[] rawIds = [.. storeIds.Select(s => s.Value)];
        IEnumerable<RollingRow> rows = await connection.QueryAsync<RollingRow>(new CommandDefinition(
            RollingMetricsSql,
            new
            {
                StoreIds = rawIds,
                WindowStartUtc = windowStartUtc.ToUniversalTime(),
                WindowEndUtc = windowEndUtc.ToUniversalTime(),
            },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        Dictionary<StoreId, RollingMetricCounts> result = new(storeIds.Count);
        foreach (RollingRow row in rows)
        {
            result[StoreId.From(row.StoreId)] = new RollingMetricCounts(
                row.CompletedOrders,
                row.CancelledOrders,
                LateShipments: 0,
                row.FaultyReturns,
                row.AverageRating);
        }

        return result;
    }

    private async Task<(DbConnection Connection, DbTransaction? Transaction)> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        return (connection, dbContext.Database.CurrentTransaction?.GetDbTransaction());
    }

    private sealed record RollingRow(
        Guid StoreId,
        int CompletedOrders,
        int CancelledOrders,
        int FaultyReturns,
        decimal AverageRating);
}
