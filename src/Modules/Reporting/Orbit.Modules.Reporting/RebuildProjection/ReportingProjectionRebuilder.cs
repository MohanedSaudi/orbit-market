using System.Data;
using System.Data.Common;
using System.Text.Json;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.Persistence;
using Orbit.Modules.Reporting.Projections;

namespace Orbit.Modules.Reporting.RebuildProjection;

internal static class ReportingProjectionTargets
{
    public const string All = "all";
    public const string DailyVendorSales = "daily_vendor_sales";
    public const string DailyFunnel = "daily_funnel";
    public const string DailyGmv = "daily_gmv";
    public const string DailyTakeRate = "daily_take_rate";

    public static readonly IReadOnlyList<string> IndividualProjections =
    [
        DailyVendorSales,
        DailyFunnel,
        DailyGmv,
        DailyTakeRate,
    ];

    public static readonly IReadOnlyList<string> AllowedTargets =
    [
        All,
        DailyVendorSales,
        DailyFunnel,
        DailyGmv,
        DailyTakeRate,
    ];

    public static bool IsValid(string? projectionName) => TryNormalize(projectionName, out _);

    public static bool TryNormalize(string? projectionName, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(projectionName))
        {
            normalized = string.Empty;
            return false;
        }

        string candidate = projectionName.Trim().ToLowerInvariant();
        if (AllowedTargets.Contains(candidate, StringComparer.Ordinal))
        {
            normalized = candidate;
            return true;
        }

        normalized = string.Empty;
        return false;
    }

    public static IReadOnlyList<string> ResolveProjections(string normalizedTarget) =>
        normalizedTarget == All ? IndividualProjections : [normalizedTarget];
}

internal interface IReportingProjectionRebuilder
{
    Task<RebuildProjectionResponse> RebuildAsync(string normalizedProjectionName, CancellationToken cancellationToken);
}

internal sealed class ReportingProjectionRebuilder(
    ReportingDbContext dbContext,
    IDbConnectionFactory connectionFactory,
    TimeProvider timeProvider) : IReportingProjectionRebuilder
{
    private const string DeleteVendorSalesSql = "DELETE FROM reporting.daily_vendor_sales;";
    private const string DeleteFunnelSql = "DELETE FROM reporting.daily_funnel;";
    private const string DeleteGmvSql = "DELETE FROM reporting.daily_gmv;";
    private const string DeleteTakeRateSql = "DELETE FROM reporting.daily_take_rate;";

    private const string SelectProcessedInboxSql = """
        SELECT type AS Type,
               payload::text AS Payload
        FROM reporting.inbox_messages
        WHERE processed_at IS NOT NULL
        ORDER BY occurred_at, event_id;
        """;

    private static readonly JsonSerializerOptions PayloadSerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    public async Task<RebuildProjectionResponse> RebuildAsync(
        string normalizedProjectionName,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> targets = ReportingProjectionTargets.ResolveProjections(normalizedProjectionName);
        HashSet<string> targetSet = new(targets, StringComparer.Ordinal);

        IDbContextTransaction? ambientEfTx = dbContext.Database.CurrentTransaction;
        if (ambientEfTx is not null)
        {
            DbConnection efConn = dbContext.Database.GetDbConnection();
            if (efConn.State != ConnectionState.Open)
            {
                await efConn.OpenAsync(cancellationToken).ConfigureAwait(false);
            }

            DbTransaction efTx = ambientEfTx.GetDbTransaction();
            int replayed = await ExecuteReplayAsync(efConn, efTx, targetSet, cancellationToken).ConfigureAwait(false);
            return new RebuildProjectionResponse(normalizedProjectionName, targets, replayed, timeProvider.GetUtcNow());
        }

        await using DbConnection conn = await connectionFactory.OpenWriteConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using DbTransaction tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        int eventsReplayed = await ExecuteReplayAsync(conn, tx, targetSet, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new RebuildProjectionResponse(normalizedProjectionName, targets, eventsReplayed, timeProvider.GetUtcNow());
    }

    private async Task<int> ExecuteReplayAsync(
        DbConnection connection,
        DbTransaction transaction,
        HashSet<string> targetSet,
        CancellationToken cancellationToken)
    {
        await ClearTargetTablesAsync(connection, transaction, targetSet, cancellationToken).ConfigureAwait(false);

        IEnumerable<InboxReplayRow> inboxRows = await connection.QueryAsync<InboxReplayRow>(
            new CommandDefinition(SelectProcessedInboxSql, transaction: transaction, cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        ReplayTransactionAccessor replayAccessor = new(connection, transaction);
        DailyVendorSalesProjection vendorSales = new(replayAccessor, connectionFactory, timeProvider);
        FunnelProjection funnel = new(replayAccessor, connectionFactory, timeProvider);
        GmvProjection gmv = new(replayAccessor, connectionFactory, timeProvider);
        TakeRateProjection takeRate = new(replayAccessor, connectionFactory, timeProvider);

        bool applyVendorSales = targetSet.Contains(ReportingProjectionTargets.DailyVendorSales);
        bool applyFunnel = targetSet.Contains(ReportingProjectionTargets.DailyFunnel);
        bool applyGmv = targetSet.Contains(ReportingProjectionTargets.DailyGmv);
        bool applyTakeRate = targetSet.Contains(ReportingProjectionTargets.DailyTakeRate);

        int replayedCount = 0;
        foreach (InboxReplayRow row in inboxRows)
        {
            bool applied = await ReplayEventAsync(
                row,
                applyVendorSales,
                applyFunnel,
                applyGmv,
                applyTakeRate,
                vendorSales,
                funnel,
                gmv,
                takeRate,
                cancellationToken).ConfigureAwait(false);

            if (applied)
            {
                replayedCount++;
            }
        }

        return replayedCount;
    }

    private static async Task ClearTargetTablesAsync(
        DbConnection connection,
        DbTransaction transaction,
        HashSet<string> targetSet,
        CancellationToken cancellationToken)
    {
        if (targetSet.Contains(ReportingProjectionTargets.DailyVendorSales))
        {
            await connection.ExecuteAsync(new CommandDefinition(DeleteVendorSalesSql, transaction: transaction, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }

        if (targetSet.Contains(ReportingProjectionTargets.DailyFunnel))
        {
            await connection.ExecuteAsync(new CommandDefinition(DeleteFunnelSql, transaction: transaction, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }

        if (targetSet.Contains(ReportingProjectionTargets.DailyGmv))
        {
            await connection.ExecuteAsync(new CommandDefinition(DeleteGmvSql, transaction: transaction, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }

        if (targetSet.Contains(ReportingProjectionTargets.DailyTakeRate))
        {
            await connection.ExecuteAsync(new CommandDefinition(DeleteTakeRateSql, transaction: transaction, cancellationToken: cancellationToken))
                .ConfigureAwait(false);
        }
    }

    private static async Task<bool> ReplayEventAsync(
        InboxReplayRow row,
        bool applyVendorSales,
        bool applyFunnel,
        bool applyGmv,
        bool applyTakeRate,
        DailyVendorSalesProjection vendorSales,
        FunnelProjection funnel,
        GmvProjection gmv,
        TakeRateProjection takeRate,
        CancellationToken cancellationToken)
    {
        switch (row.Type)
        {
            case OrderingEventTypes.CheckoutStarted:
                if (!applyFunnel)
                {
                    return false;
                }

                CheckoutStartedIntegrationEvent? checkout = Deserialize<CheckoutStartedIntegrationEvent>(row.Payload);
                if (checkout is null)
                {
                    return false;
                }

                await funnel.ApplyCheckoutStartedAsync(checkout.OccurredAt, row.Type, cancellationToken).ConfigureAwait(false);
                return true;

            case OrderingEventTypes.OrderGroupPlaced:
                if (!applyFunnel && !applyGmv)
                {
                    return false;
                }

                OrderGroupPlacedIntegrationEvent? placed = Deserialize<OrderGroupPlacedIntegrationEvent>(row.Payload);
                if (placed is null)
                {
                    return false;
                }

                if (applyFunnel)
                {
                    await funnel.ApplyOrderGroupPlacedAsync(placed.OccurredAt, row.Type, cancellationToken).ConfigureAwait(false);
                }

                if (applyGmv)
                {
                    await gmv.ApplyOrderGroupPlacedAsync(placed.OccurredAt, placed.CurrencyCode, placed.GrandTotalMinorUnits, row.Type, cancellationToken).ConfigureAwait(false);
                }

                return true;

            case OrderingEventTypes.OrderCancelled:
                if (!applyVendorSales && !applyFunnel)
                {
                    return false;
                }

                OrderCancelledIntegrationEvent? cancelled = Deserialize<OrderCancelledIntegrationEvent>(row.Payload);
                if (cancelled is null)
                {
                    return false;
                }

                if (applyVendorSales)
                {
                    await vendorSales.ApplyOrderCancelledAsync(cancelled.OccurredAt, cancelled.StoreId, cancelled.CurrencyCode, cancelled.RefundableMinorUnits, row.Type, cancellationToken).ConfigureAwait(false);
                }

                if (applyFunnel)
                {
                    await funnel.ApplyOrderCancelledAsync(cancelled.OccurredAt, row.Type, cancellationToken).ConfigureAwait(false);
                }

                return true;

            case OrderingEventTypes.OrderCompleted:
                if (!applyVendorSales && !applyFunnel)
                {
                    return false;
                }

                OrderCompletedIntegrationEvent? completed = Deserialize<OrderCompletedIntegrationEvent>(row.Payload);
                if (completed is null)
                {
                    return false;
                }

                if (applyVendorSales)
                {
                    await vendorSales.ApplyOrderCompletedAsync(completed.OccurredAt, completed.StoreId, completed.CurrencyCode, completed.TotalMinorUnits, row.Type, cancellationToken).ConfigureAwait(false);
                }

                if (applyFunnel)
                {
                    await funnel.ApplyOrderCompletedAsync(completed.OccurredAt, row.Type, cancellationToken).ConfigureAwait(false);
                }

                return true;

            case PaymentsEventTypes.PaymentCaptured:
                if (!applyFunnel && !applyGmv && !applyTakeRate)
                {
                    return false;
                }

                PaymentCapturedIntegrationEvent? captured = Deserialize<PaymentCapturedIntegrationEvent>(row.Payload);
                if (captured is null)
                {
                    return false;
                }

                if (applyFunnel)
                {
                    await funnel.ApplyPaymentCapturedAsync(captured.OccurredAt, row.Type, cancellationToken).ConfigureAwait(false);
                }

                if (applyGmv)
                {
                    await gmv.ApplyPaymentCapturedAsync(captured.OccurredAt, captured.CurrencyCode, captured.CapturedAmountMinorUnits, row.Type, cancellationToken).ConfigureAwait(false);
                }

                if (applyTakeRate)
                {
                    await takeRate.ApplyPaymentCapturedAsync(captured.OccurredAt, captured.CurrencyCode, captured.CapturedAmountMinorUnits, row.Type, cancellationToken).ConfigureAwait(false);
                }

                return true;

            case PaymentsEventTypes.RefundIssued:
                if (!applyGmv && !applyTakeRate)
                {
                    return false;
                }

                RefundIssuedIntegrationEvent? refunded = Deserialize<RefundIssuedIntegrationEvent>(row.Payload);
                if (refunded is null)
                {
                    return false;
                }

                if (applyGmv)
                {
                    await gmv.ApplyRefundIssuedAsync(refunded.OccurredAt, refunded.CurrencyCode, refunded.RefundAmountMinorUnits, row.Type, cancellationToken).ConfigureAwait(false);
                }

                if (applyTakeRate)
                {
                    await takeRate.ApplyRefundIssuedAsync(refunded.OccurredAt, refunded.CurrencyCode, refunded.RefundAmountMinorUnits, row.Type, cancellationToken).ConfigureAwait(false);
                }

                return true;

            case PaymentsEventTypes.EscrowReleased:
                if (!applyVendorSales && !applyTakeRate)
                {
                    return false;
                }

                EscrowReleasedIntegrationEvent? released = Deserialize<EscrowReleasedIntegrationEvent>(row.Payload);
                if (released is null)
                {
                    return false;
                }

                if (applyVendorSales)
                {
                    await vendorSales.ApplyEscrowReleasedAsync(released.OccurredAt, released.VendorId, released.CurrencyCode, released.AmountMinorUnits, row.Type, cancellationToken).ConfigureAwait(false);
                }

                if (applyTakeRate)
                {
                    await takeRate.ApplyEscrowReleasedAsync(released.OccurredAt, released.CurrencyCode, released.AmountMinorUnits, row.Type, cancellationToken).ConfigureAwait(false);
                }

                return true;

            case PaymentsEventTypes.CommissionCharged:
                if (!applyVendorSales && !applyTakeRate)
                {
                    return false;
                }

                CommissionChargedIntegrationEvent? commission = Deserialize<CommissionChargedIntegrationEvent>(row.Payload);
                if (commission is null)
                {
                    return false;
                }

                if (applyVendorSales)
                {
                    await vendorSales.ApplyCommissionChargedAsync(commission.OccurredAt, commission.VendorId, commission.CurrencyCode, commission.CommissionMinorUnits, row.Type, cancellationToken).ConfigureAwait(false);
                }

                if (applyTakeRate)
                {
                    await takeRate.ApplyCommissionChargedAsync(commission.OccurredAt, commission.CurrencyCode, commission.CommissionMinorUnits, row.Type, cancellationToken).ConfigureAwait(false);
                }

                return true;

            default:
                return false;
        }
    }

    private static TEvent? Deserialize<TEvent>(string payload)
        where TEvent : class
        => JsonSerializer.Deserialize<TEvent>(payload, PayloadSerializerOptions);

    private sealed class InboxReplayRow
    {
        public string Type { get; init; } = string.Empty;
        public string Payload { get; init; } = string.Empty;
    }

    private sealed class ReplayTransactionAccessor(DbConnection connection, DbTransaction transaction)
        : IConsumerTransactionAccessor
    {
        public bool HasActiveTransaction => true;

        public string Schema => ReportingDbContext.SchemaName;

        public Task<int> ExecuteAsync(
            string sql,
            object? param = null,
            int? commandTimeout = null,
            CancellationToken cancellationToken = default)
            => connection.ExecuteAsync(new CommandDefinition(
                sql,
                param,
                transaction: transaction,
                commandTimeout: commandTimeout,
                cancellationToken: cancellationToken));

        public Task<IEnumerable<T>> QueryAsync<T>(
            string sql,
            object? param = null,
            int? commandTimeout = null,
            CancellationToken cancellationToken = default)
            => connection.QueryAsync<T>(new CommandDefinition(
                sql,
                param,
                transaction: transaction,
                commandTimeout: commandTimeout,
                cancellationToken: cancellationToken));

        public Task<T> QuerySingleAsync<T>(
            string sql,
            object? param = null,
            int? commandTimeout = null,
            CancellationToken cancellationToken = default)
            => connection.QuerySingleAsync<T>(new CommandDefinition(
                sql,
                param,
                transaction: transaction,
                commandTimeout: commandTimeout,
                cancellationToken: cancellationToken));

        public Task<T?> QuerySingleOrDefaultAsync<T>(
            string sql,
            object? param = null,
            int? commandTimeout = null,
            CancellationToken cancellationToken = default)
            => connection.QuerySingleOrDefaultAsync<T>(new CommandDefinition(
                sql,
                param,
                transaction: transaction,
                commandTimeout: commandTimeout,
                cancellationToken: cancellationToken));

        public Task<T?> ExecuteScalarAsync<T>(
            string sql,
            object? param = null,
            int? commandTimeout = null,
            CancellationToken cancellationToken = default)
            => connection.ExecuteScalarAsync<T>(new CommandDefinition(
                sql,
                param,
                transaction: transaction,
                commandTimeout: commandTimeout,
                cancellationToken: cancellationToken));
    }
}
