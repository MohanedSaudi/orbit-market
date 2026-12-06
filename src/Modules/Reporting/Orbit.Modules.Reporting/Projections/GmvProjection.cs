using System.Data.Common;

using Dapper;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Modules.Reporting.Projections;

internal sealed class GmvProjection : IGmvReader
{
    private const string ProjectionName = "daily_gmv";

    private readonly IConsumerTransactionAccessor? _txAccessor;
    private readonly IDbConnectionFactory _connectionFactory;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public GmvProjection(
        IDbConnectionFactory connectionFactory,
        TimeProvider timeProvider,
        IConsumerTransactionAccessor? txAccessor = null)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _txAccessor = txAccessor;
    }

    public GmvProjection(
        IConsumerTransactionAccessor txAccessor,
        IDbConnectionFactory connectionFactory,
        TimeProvider timeProvider)
        : this(connectionFactory, timeProvider, txAccessor ?? throw new ArgumentNullException(nameof(txAccessor)))
    {
    }

    private const string UpsertSql = """
        INSERT INTO reporting.daily_gmv (
            metric_date,
            currency_code,
            order_group_count,
            placed_gmv_minor_units,
            captured_gmv_minor_units,
            refunded_minor_units,
            last_projected_at)
        VALUES (
            CAST(@MetricDate AS date),
            @CurrencyCode,
            @OrderGroupCountDelta,
            @PlacedGmvDelta,
            @CapturedGmvDelta,
            @RefundedDelta,
            @LastProjectedAt)
        ON CONFLICT (metric_date, currency_code) DO UPDATE SET
            order_group_count = reporting.daily_gmv.order_group_count + EXCLUDED.order_group_count,
            placed_gmv_minor_units = reporting.daily_gmv.placed_gmv_minor_units + EXCLUDED.placed_gmv_minor_units,
            captured_gmv_minor_units = reporting.daily_gmv.captured_gmv_minor_units + EXCLUDED.captured_gmv_minor_units,
            refunded_minor_units = reporting.daily_gmv.refunded_minor_units + EXCLUDED.refunded_minor_units,
            last_projected_at = GREATEST(reporting.daily_gmv.last_projected_at, EXCLUDED.last_projected_at);
        """;

    private const string SelectRangeSql = """
        SELECT to_char(metric_date, 'YYYY-MM-DD') AS MetricDateText,
               currency_code AS CurrencyCode,
               order_group_count AS OrderGroupCount,
               placed_gmv_minor_units AS PlacedGmvMinorUnits,
               captured_gmv_minor_units AS CapturedGmvMinorUnits,
               refunded_minor_units AS RefundedMinorUnits,
               last_projected_at AS LastProjectedAt
        FROM reporting.daily_gmv
        WHERE metric_date >= CAST(@FromDate AS date)
          AND metric_date <= CAST(@ToDate AS date)
          AND (@CurrencyCode IS NULL OR currency_code = @CurrencyCode)
        ORDER BY metric_date, currency_code;
        """;

    public Task ApplyOrderGroupPlacedAsync(
        DateTimeOffset occurredAt,
        string currencyCode,
        long grandTotalMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, currencyCode, 1, grandTotalMinorUnits, 0, 0, eventType, cancellationToken);

    public Task ApplyPaymentCapturedAsync(
        DateTimeOffset occurredAt,
        string currencyCode,
        long capturedAmountMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, currencyCode, 0, 0, capturedAmountMinorUnits, 0, eventType, cancellationToken);

    public Task ApplyRefundIssuedAsync(
        DateTimeOffset occurredAt,
        string currencyCode,
        long refundAmountMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, currencyCode, 0, 0, 0, refundAmountMinorUnits, eventType, cancellationToken);

    public async Task<ProjectionSnapshot<GmvRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        string? currencyCode,
        CancellationToken cancellationToken)
    {
        string? normalizedCurrency = string.IsNullOrWhiteSpace(currencyCode)
            ? null
            : ReportingFreshness.NormalizeCurrency(currencyCode);

        await using DbConnection conn = await _connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        IEnumerable<GmvDbRow> dbRows = await conn.QueryAsync<GmvDbRow>(
            new CommandDefinition(
                SelectRangeSql,
                new
                {
                    FromDate = ReportingFreshness.FormatDate(fromDate),
                    ToDate = ReportingFreshness.FormatDate(toDate),
                    CurrencyCode = normalizedCurrency,
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        GmvRow[] rows =
        [
            .. dbRows.Select(r => new GmvRow(
                ReportingFreshness.ParseDate(r.MetricDateText),
                r.CurrencyCode,
                r.OrderGroupCount,
                r.PlacedGmvMinorUnits,
                r.CapturedGmvMinorUnits,
                r.RefundedMinorUnits,
                r.LastProjectedAt)),
        ];

        return ProjectionSnapshot<GmvRow>.Create(rows, r => r.LastProjectedAt, _timeProvider.GetUtcNow());
    }

    private async Task UpsertAsync(
        DateTimeOffset occurredAt,
        string currencyCode,
        int orderGroupCountDelta,
        long placedGmvDelta,
        long capturedGmvDelta,
        long refundedDelta,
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
                CurrencyCode = ReportingFreshness.NormalizeCurrency(currencyCode),
                OrderGroupCountDelta = orderGroupCountDelta,
                PlacedGmvDelta = placedGmvDelta,
                CapturedGmvDelta = capturedGmvDelta,
                RefundedDelta = refundedDelta,
                LastProjectedAt = projectedAt,
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ReportingTelemetry.RecordApplied(ProjectionName, eventType, occurredAt, projectedAt);
    }

    private sealed class GmvDbRow
    {
        public string MetricDateText { get; init; } = string.Empty;
        public string CurrencyCode { get; init; } = string.Empty;
        public int OrderGroupCount { get; init; }
        public long PlacedGmvMinorUnits { get; init; }
        public long CapturedGmvMinorUnits { get; init; }
        public long RefundedMinorUnits { get; init; }
        public DateTimeOffset LastProjectedAt { get; init; }
    }
}
