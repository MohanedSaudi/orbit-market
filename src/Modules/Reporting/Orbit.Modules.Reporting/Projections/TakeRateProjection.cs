using System.Data.Common;

using Dapper;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Modules.Reporting.Projections;

internal sealed class TakeRateProjection : ITakeRateReader
{
    private const string ProjectionName = "daily_take_rate";

    private readonly IConsumerTransactionAccessor? _txAccessor;
    private readonly IDbConnectionFactory _connectionFactory;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public TakeRateProjection(
        IDbConnectionFactory connectionFactory,
        TimeProvider timeProvider,
        IConsumerTransactionAccessor? txAccessor = null)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _txAccessor = txAccessor;
    }

    public TakeRateProjection(
        IConsumerTransactionAccessor txAccessor,
        IDbConnectionFactory connectionFactory,
        TimeProvider timeProvider)
        : this(connectionFactory, timeProvider, txAccessor ?? throw new ArgumentNullException(nameof(txAccessor)))
    {
    }

    private const string UpsertSql = """
        INSERT INTO reporting.daily_take_rate (
            metric_date,
            currency_code,
            captured_gmv_minor_units,
            refunded_minor_units,
            commission_minor_units,
            escrow_released_minor_units,
            last_projected_at)
        VALUES (
            CAST(@MetricDate AS date),
            @CurrencyCode,
            @CapturedGmvDelta,
            @RefundedDelta,
            @CommissionDelta,
            @EscrowReleasedDelta,
            @LastProjectedAt)
        ON CONFLICT (metric_date, currency_code) DO UPDATE SET
            captured_gmv_minor_units = reporting.daily_take_rate.captured_gmv_minor_units + EXCLUDED.captured_gmv_minor_units,
            refunded_minor_units = reporting.daily_take_rate.refunded_minor_units + EXCLUDED.refunded_minor_units,
            commission_minor_units = reporting.daily_take_rate.commission_minor_units + EXCLUDED.commission_minor_units,
            escrow_released_minor_units = reporting.daily_take_rate.escrow_released_minor_units + EXCLUDED.escrow_released_minor_units,
            last_projected_at = GREATEST(reporting.daily_take_rate.last_projected_at, EXCLUDED.last_projected_at);
        """;

    private const string SelectRangeSql = """
        SELECT to_char(metric_date, 'YYYY-MM-DD') AS MetricDateText,
               currency_code AS CurrencyCode,
               captured_gmv_minor_units AS CapturedGmvMinorUnits,
               refunded_minor_units AS RefundedMinorUnits,
               commission_minor_units AS CommissionMinorUnits,
               escrow_released_minor_units AS EscrowReleasedMinorUnits,
               last_projected_at AS LastProjectedAt
        FROM reporting.daily_take_rate
        WHERE metric_date >= CAST(@FromDate AS date)
          AND metric_date <= CAST(@ToDate AS date)
          AND (@CurrencyCode IS NULL OR currency_code = @CurrencyCode)
        ORDER BY metric_date, currency_code;
        """;

    public Task ApplyPaymentCapturedAsync(
        DateTimeOffset occurredAt,
        string currencyCode,
        long capturedAmountMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, currencyCode, capturedAmountMinorUnits, 0, 0, 0, eventType, cancellationToken);

    public Task ApplyRefundIssuedAsync(
        DateTimeOffset occurredAt,
        string currencyCode,
        long refundAmountMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, currencyCode, 0, refundAmountMinorUnits, 0, 0, eventType, cancellationToken);

    public Task ApplyCommissionChargedAsync(
        DateTimeOffset occurredAt,
        string currencyCode,
        long commissionMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, currencyCode, 0, 0, commissionMinorUnits, 0, eventType, cancellationToken);

    public Task ApplyEscrowReleasedAsync(
        DateTimeOffset occurredAt,
        string currencyCode,
        long amountMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, currencyCode, 0, 0, 0, amountMinorUnits, eventType, cancellationToken);

    public async Task<ProjectionSnapshot<TakeRateRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        string? currencyCode,
        CancellationToken cancellationToken)
    {
        string? normalizedCurrency = string.IsNullOrWhiteSpace(currencyCode)
            ? null
            : ReportingFreshness.NormalizeCurrency(currencyCode);

        await using DbConnection conn = await _connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        IEnumerable<TakeRateDbRow> dbRows = await conn.QueryAsync<TakeRateDbRow>(
            new CommandDefinition(
                SelectRangeSql,
                new
                {
                    FromDate = ReportingFreshness.FormatDate(fromDate),
                    ToDate = ReportingFreshness.FormatDate(toDate),
                    CurrencyCode = normalizedCurrency,
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        TakeRateRow[] rows =
        [
            .. dbRows.Select(r => new TakeRateRow(
                ReportingFreshness.ParseDate(r.MetricDateText),
                r.CurrencyCode,
                r.CapturedGmvMinorUnits,
                r.RefundedMinorUnits,
                r.CommissionMinorUnits,
                r.EscrowReleasedMinorUnits,
                r.LastProjectedAt)),
        ];

        return ProjectionSnapshot<TakeRateRow>.Create(rows, r => r.LastProjectedAt, _timeProvider.GetUtcNow());
    }

    private async Task UpsertAsync(
        DateTimeOffset occurredAt,
        string currencyCode,
        long capturedGmvDelta,
        long refundedDelta,
        long commissionDelta,
        long escrowReleasedDelta,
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
                CapturedGmvDelta = capturedGmvDelta,
                RefundedDelta = refundedDelta,
                CommissionDelta = commissionDelta,
                EscrowReleasedDelta = escrowReleasedDelta,
                LastProjectedAt = projectedAt,
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ReportingTelemetry.RecordApplied(ProjectionName, eventType, occurredAt, projectedAt);
    }

    private sealed class TakeRateDbRow
    {
        public string MetricDateText { get; init; } = string.Empty;
        public string CurrencyCode { get; init; } = string.Empty;
        public long CapturedGmvMinorUnits { get; init; }
        public long RefundedMinorUnits { get; init; }
        public long CommissionMinorUnits { get; init; }
        public long EscrowReleasedMinorUnits { get; init; }
        public DateTimeOffset LastProjectedAt { get; init; }
    }
}
