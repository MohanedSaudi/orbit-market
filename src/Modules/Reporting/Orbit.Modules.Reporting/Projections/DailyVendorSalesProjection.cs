using System.Data.Common;

using Dapper;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Modules.Reporting.Projections;

internal sealed class DailyVendorSalesProjection : IDailyVendorSalesReader
{
    private const string ProjectionName = "daily_vendor_sales";

    private readonly IConsumerTransactionAccessor? _txAccessor;
    private readonly IDbConnectionFactory _connectionFactory;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public DailyVendorSalesProjection(
        IDbConnectionFactory connectionFactory,
        TimeProvider timeProvider,
        IConsumerTransactionAccessor? txAccessor = null)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _txAccessor = txAccessor;
    }

    public DailyVendorSalesProjection(
        IConsumerTransactionAccessor txAccessor,
        IDbConnectionFactory connectionFactory,
        TimeProvider timeProvider)
        : this(connectionFactory, timeProvider, txAccessor ?? throw new ArgumentNullException(nameof(txAccessor)))
    {
    }

    private const string UpsertSql = """
        INSERT INTO reporting.daily_vendor_sales (
            sale_date,
            vendor_id,
            currency_code,
            completed_order_count,
            cancelled_order_count,
            gross_sales_minor_units,
            cancelled_minor_units,
            commission_minor_units,
            escrow_released_minor_units,
            last_projected_at)
        VALUES (
            CAST(@SaleDate AS date),
            @VendorId,
            @CurrencyCode,
            @CompletedOrderDelta,
            @CancelledOrderDelta,
            @GrossSalesDelta,
            @CancelledMinorUnitsDelta,
            @CommissionDelta,
            @EscrowReleasedDelta,
            @LastProjectedAt)
        ON CONFLICT (sale_date, vendor_id, currency_code) DO UPDATE SET
            completed_order_count = reporting.daily_vendor_sales.completed_order_count + EXCLUDED.completed_order_count,
            cancelled_order_count = reporting.daily_vendor_sales.cancelled_order_count + EXCLUDED.cancelled_order_count,
            gross_sales_minor_units = reporting.daily_vendor_sales.gross_sales_minor_units + EXCLUDED.gross_sales_minor_units,
            cancelled_minor_units = reporting.daily_vendor_sales.cancelled_minor_units + EXCLUDED.cancelled_minor_units,
            commission_minor_units = reporting.daily_vendor_sales.commission_minor_units + EXCLUDED.commission_minor_units,
            escrow_released_minor_units = reporting.daily_vendor_sales.escrow_released_minor_units + EXCLUDED.escrow_released_minor_units,
            last_projected_at = GREATEST(reporting.daily_vendor_sales.last_projected_at, EXCLUDED.last_projected_at);
        """;

    private const string SelectByVendorSql = """
        SELECT to_char(sale_date, 'YYYY-MM-DD') AS SaleDateText,
               vendor_id AS VendorId,
               currency_code AS CurrencyCode,
               completed_order_count AS CompletedOrderCount,
               cancelled_order_count AS CancelledOrderCount,
               gross_sales_minor_units AS GrossSalesMinorUnits,
               cancelled_minor_units AS CancelledMinorUnits,
               commission_minor_units AS CommissionMinorUnits,
               escrow_released_minor_units AS EscrowReleasedMinorUnits,
               last_projected_at AS LastProjectedAt
        FROM reporting.daily_vendor_sales
        WHERE vendor_id = @VendorId
          AND sale_date >= CAST(@FromDate AS date)
          AND sale_date <= CAST(@ToDate AS date)
        ORDER BY sale_date, currency_code;
        """;

    public Task ApplyOrderCompletedAsync(
        DateTimeOffset occurredAt,
        Guid vendorId,
        string currencyCode,
        long totalMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, vendorId, currencyCode, 1, 0, totalMinorUnits, 0, 0, 0, eventType, cancellationToken);

    public Task ApplyOrderCancelledAsync(
        DateTimeOffset occurredAt,
        Guid vendorId,
        string currencyCode,
        long refundableMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, vendorId, currencyCode, 0, 1, 0, refundableMinorUnits, 0, 0, eventType, cancellationToken);

    public Task ApplyLineCancelledAsync(
        DateTimeOffset occurredAt,
        Guid vendorId,
        string currencyCode,
        long lineNetMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, vendorId, currencyCode, 0, 0, 0, lineNetMinorUnits, 0, 0, eventType, cancellationToken);

    public Task ApplyReturnCompletedAsync(
        DateTimeOffset occurredAt,
        Guid vendorId,
        string currencyCode,
        long refundMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, vendorId, currencyCode, 0, 0, 0, refundMinorUnits, 0, 0, eventType, cancellationToken);

    public Task ApplyCommissionChargedAsync(
        DateTimeOffset occurredAt,
        Guid vendorId,
        string currencyCode,
        long commissionMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, vendorId, currencyCode, 0, 0, 0, 0, commissionMinorUnits, 0, eventType, cancellationToken);

    public Task ApplyEscrowReleasedAsync(
        DateTimeOffset occurredAt,
        Guid vendorId,
        string currencyCode,
        long amountMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, vendorId, currencyCode, 0, 0, 0, 0, 0, amountMinorUnits, eventType, cancellationToken);

    public async Task<ProjectionSnapshot<DailyVendorSalesRow>> GetByVendorAsync(
        Guid vendorId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        await using DbConnection conn = await _connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        IEnumerable<DailyVendorSalesDbRow> dbRows = await conn.QueryAsync<DailyVendorSalesDbRow>(
            new CommandDefinition(
                SelectByVendorSql,
                new
                {
                    VendorId = vendorId,
                    FromDate = ReportingFreshness.FormatDate(fromDate),
                    ToDate = ReportingFreshness.FormatDate(toDate),
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        DailyVendorSalesRow[] rows =
        [
            .. dbRows.Select(r => new DailyVendorSalesRow(
                ReportingFreshness.ParseDate(r.SaleDateText),
                r.VendorId,
                r.CurrencyCode,
                r.CompletedOrderCount,
                r.CancelledOrderCount,
                r.GrossSalesMinorUnits,
                r.CancelledMinorUnits,
                r.CommissionMinorUnits,
                r.EscrowReleasedMinorUnits,
                r.LastProjectedAt)),
        ];

        return ProjectionSnapshot<DailyVendorSalesRow>.Create(rows, r => r.LastProjectedAt, _timeProvider.GetUtcNow());
    }

    private async Task UpsertAsync(
        DateTimeOffset occurredAt,
        Guid vendorId,
        string currencyCode,
        int completedOrderDelta,
        int cancelledOrderDelta,
        long grossSalesDelta,
        long cancelledMinorUnitsDelta,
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
                SaleDate = ReportingFreshness.FormatUtcDate(occurredAt),
                VendorId = vendorId,
                CurrencyCode = ReportingFreshness.NormalizeCurrency(currencyCode),
                CompletedOrderDelta = completedOrderDelta,
                CancelledOrderDelta = cancelledOrderDelta,
                GrossSalesDelta = grossSalesDelta,
                CancelledMinorUnitsDelta = cancelledMinorUnitsDelta,
                CommissionDelta = commissionDelta,
                EscrowReleasedDelta = escrowReleasedDelta,
                LastProjectedAt = projectedAt,
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ReportingTelemetry.RecordApplied(ProjectionName, eventType, occurredAt, projectedAt);
    }

    private sealed class DailyVendorSalesDbRow
    {
        public string SaleDateText { get; init; } = string.Empty;
        public Guid VendorId { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public int CompletedOrderCount { get; init; }
        public int CancelledOrderCount { get; init; }
        public long GrossSalesMinorUnits { get; init; }
        public long CancelledMinorUnits { get; init; }
        public long CommissionMinorUnits { get; init; }
        public long EscrowReleasedMinorUnits { get; init; }
        public DateTimeOffset LastProjectedAt { get; init; }
    }
}
