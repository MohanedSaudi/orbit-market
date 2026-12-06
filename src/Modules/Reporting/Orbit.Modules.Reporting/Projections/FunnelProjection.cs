using System.Data.Common;

using Dapper;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Modules.Reporting.Projections;

internal sealed class FunnelProjection : IFunnelReader
{
    private const string ProjectionName = "daily_funnel";

    private readonly IConsumerTransactionAccessor? _txAccessor;
    private readonly IDbConnectionFactory _connectionFactory;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public FunnelProjection(
        IDbConnectionFactory connectionFactory,
        TimeProvider timeProvider,
        IConsumerTransactionAccessor? txAccessor = null)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _txAccessor = txAccessor;
    }

    public FunnelProjection(
        IConsumerTransactionAccessor txAccessor,
        IDbConnectionFactory connectionFactory,
        TimeProvider timeProvider)
        : this(connectionFactory, timeProvider, txAccessor ?? throw new ArgumentNullException(nameof(txAccessor)))
    {
    }

    private const string UpsertSql = """
        INSERT INTO reporting.daily_funnel (
            metric_date,
            checkouts_started,
            order_groups_placed,
            payments_captured,
            orders_completed,
            orders_cancelled,
            last_projected_at)
        VALUES (
            CAST(@MetricDate AS date),
            @CheckoutsStartedDelta,
            @OrderGroupsPlacedDelta,
            @PaymentsCapturedDelta,
            @OrdersCompletedDelta,
            @OrdersCancelledDelta,
            @LastProjectedAt)
        ON CONFLICT (metric_date) DO UPDATE SET
            checkouts_started = reporting.daily_funnel.checkouts_started + EXCLUDED.checkouts_started,
            order_groups_placed = reporting.daily_funnel.order_groups_placed + EXCLUDED.order_groups_placed,
            payments_captured = reporting.daily_funnel.payments_captured + EXCLUDED.payments_captured,
            orders_completed = reporting.daily_funnel.orders_completed + EXCLUDED.orders_completed,
            orders_cancelled = reporting.daily_funnel.orders_cancelled + EXCLUDED.orders_cancelled,
            last_projected_at = GREATEST(reporting.daily_funnel.last_projected_at, EXCLUDED.last_projected_at);
        """;

    private const string SelectRangeSql = """
        SELECT to_char(metric_date, 'YYYY-MM-DD') AS MetricDateText,
               checkouts_started AS CheckoutsStarted,
               order_groups_placed AS OrderGroupsPlaced,
               payments_captured AS PaymentsCaptured,
               orders_completed AS OrdersCompleted,
               orders_cancelled AS OrdersCancelled,
               last_projected_at AS LastProjectedAt
        FROM reporting.daily_funnel
        WHERE metric_date >= CAST(@FromDate AS date)
          AND metric_date <= CAST(@ToDate AS date)
        ORDER BY metric_date;
        """;

    public Task ApplyCheckoutStartedAsync(DateTimeOffset occurredAt, string eventType, CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, 1, 0, 0, 0, 0, eventType, cancellationToken);

    public Task ApplyOrderGroupPlacedAsync(DateTimeOffset occurredAt, string eventType, CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, 0, 1, 0, 0, 0, eventType, cancellationToken);

    public Task ApplyPaymentCapturedAsync(DateTimeOffset occurredAt, string eventType, CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, 0, 0, 1, 0, 0, eventType, cancellationToken);

    public Task ApplyOrderCompletedAsync(DateTimeOffset occurredAt, string eventType, CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, 0, 0, 0, 1, 0, eventType, cancellationToken);

    public Task ApplyOrderCancelledAsync(DateTimeOffset occurredAt, string eventType, CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, 0, 0, 0, 0, 1, eventType, cancellationToken);

    public async Task<ProjectionSnapshot<FunnelRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        await using DbConnection conn = await _connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        IEnumerable<FunnelDbRow> dbRows = await conn.QueryAsync<FunnelDbRow>(
            new CommandDefinition(
                SelectRangeSql,
                new
                {
                    FromDate = ReportingFreshness.FormatDate(fromDate),
                    ToDate = ReportingFreshness.FormatDate(toDate),
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        FunnelRow[] rows =
        [
            .. dbRows.Select(r => new FunnelRow(
                ReportingFreshness.ParseDate(r.MetricDateText),
                r.CheckoutsStarted,
                r.OrderGroupsPlaced,
                r.PaymentsCaptured,
                r.OrdersCompleted,
                r.OrdersCancelled,
                r.LastProjectedAt)),
        ];

        return ProjectionSnapshot<FunnelRow>.Create(rows, r => r.LastProjectedAt, _timeProvider.GetUtcNow());
    }

    private async Task UpsertAsync(
        DateTimeOffset occurredAt,
        int checkoutsStartedDelta,
        int orderGroupsPlacedDelta,
        int paymentsCapturedDelta,
        int ordersCompletedDelta,
        int ordersCancelledDelta,
        string eventType,
        CancellationToken cancellationToken)
    {
        IConsumerTransactionAccessor tx = _txAccessor
            ?? throw new InvalidOperationException("An active IConsumerTransactionAccessor is required for projection writes.");
        DateTimeOffset projectedAt = _timeProvider.GetUtcNow();
        await tx.ExecuteAsync(
            UpsertSql,
            new
            {
                MetricDate = ReportingFreshness.FormatUtcDate(occurredAt),
                CheckoutsStartedDelta = checkoutsStartedDelta,
                OrderGroupsPlacedDelta = orderGroupsPlacedDelta,
                PaymentsCapturedDelta = paymentsCapturedDelta,
                OrdersCompletedDelta = ordersCompletedDelta,
                OrdersCancelledDelta = ordersCancelledDelta,
                LastProjectedAt = projectedAt,
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ReportingTelemetry.RecordApplied(ProjectionName, eventType, occurredAt, projectedAt);
    }

    private sealed class FunnelDbRow
    {
        public string MetricDateText { get; init; } = string.Empty;
        public int CheckoutsStarted { get; init; }
        public int OrderGroupsPlaced { get; init; }
        public int PaymentsCaptured { get; init; }
        public int OrdersCompleted { get; init; }
        public int OrdersCancelled { get; init; }
        public DateTimeOffset LastProjectedAt { get; init; }
    }
}
