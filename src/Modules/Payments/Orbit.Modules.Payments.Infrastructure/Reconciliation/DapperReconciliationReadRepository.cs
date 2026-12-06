using System.Data.Common;
using System.Globalization;

using Dapper;

using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Reconciliation;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Reconciliation;
using Orbit.Modules.Payments.Infrastructure.Ledger;

namespace Orbit.Modules.Payments.Infrastructure.Reconciliation;

internal sealed class DapperReconciliationReadRepository(IDbConnectionFactory connectionFactory)
    : IReconciliationLedgerReader, IReconciliationReadRepository
{
    private const string DailyCashMovementsSql = """
        SELECT
            pi.provider_transaction_id AS ProviderTransactionId,
            pi.id AS PaymentIntentId,
            CASE WHEN jl.debit_minor_units > 0 THEN 'Capture' ELSE 'Refund' END AS OperationType,
            CASE WHEN jl.debit_minor_units > 0 THEN jl.debit_minor_units ELSE jl.credit_minor_units END AS AmountMinorUnits
        FROM payments.journal_entries je
        INNER JOIN payments.journal_lines jl ON jl.journal_entry_id = je.id
        INNER JOIN payments.ledger_accounts la ON la.id = jl.ledger_account_id
        INNER JOIN payments.payment_intents pi ON pi.id::text = je.reference_id
        WHERE la.code = @PlatformCashCode
          AND je.currency_code = @CurrencyCode
          AND je.reference_type IN ('PaymentCapture', 'PaymentRefund')
          AND je.posted_at >= @DayStartUtc
          AND je.posted_at < @DayEndUtc
          AND pi.provider_name = @ProviderName
          AND pi.provider_transaction_id IS NOT NULL
        ORDER BY je.posted_at ASC, jl.id ASC;
        """;

    private const string GetRunSql = """
        SELECT
            id AS ReconciliationRunId,
            report_date::timestamp AS ReportDate,
            provider_name AS ProviderName,
            currency_code AS CurrencyCode,
            status AS Status,
            ledger_item_count AS LedgerItemCount,
            provider_item_count AS ProviderItemCount,
            ledger_net_minor_units AS LedgerNetMinorUnits,
            provider_net_minor_units AS ProviderNetMinorUnits,
            executed_at AS ExecutedAt
        FROM payments.reconciliation_runs
        WHERE report_date = CAST(@ReportDate AS date)
          AND provider_name = @ProviderName
          AND currency_code = @CurrencyCode;
        """;

    private const string GetDiscrepanciesSql = """
        SELECT
            id AS DiscrepancyId,
            type AS Type,
            provider_transaction_id AS ProviderTransactionId,
            payment_intent_id AS PaymentIntentId,
            operation_type AS OperationType,
            expected_ledger_minor_units AS ExpectedLedgerMinorUnits,
            provider_reported_minor_units AS ProviderReportedMinorUnits,
            difference_minor_units AS DifferenceMinorUnits,
            expected_ledger_currency_code AS CurrencyCode,
            description AS Description
        FROM payments.reconciliation_discrepancies
        WHERE reconciliation_run_id = @ReconciliationRunId
        ORDER BY provider_transaction_id ASC, operation_type ASC;
        """;

    public async Task<IReadOnlyList<LedgerSettlementItem>> GetDailyCashMovementsAsync(
        DateOnly reportDate,
        string providerName,
        Currency currency,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(currency);

        DateTimeOffset dayStartUtc = new(reportDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), TimeSpan.Zero);
        DateTimeOffset dayEndUtc = dayStartUtc.AddDays(1);
        string cashCode = PlatformLedgerAccountProvider.PlatformCashCode(currency.Code);
        string normalizedProvider = providerName.Trim().ToLowerInvariant();

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        List<LedgerCashMovementRow> rows = [.. await connection
            .QueryAsync<LedgerCashMovementRow>(new CommandDefinition(
                DailyCashMovementsSql,
                new
                {
                    PlatformCashCode = cashCode,
                    CurrencyCode = currency.Code,
                    DayStartUtc = dayStartUtc,
                    DayEndUtc = dayEndUtc,
                    ProviderName = normalizedProvider,
                },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false)];

        List<LedgerSettlementItem> items = new(rows.Count);
        foreach (LedgerCashMovementRow row in rows)
        {
            SettlementOperationType opType = Enum.Parse<SettlementOperationType>(row.OperationType, ignoreCase: true);
            Money amount = Money.FromMinorUnits(row.AmountMinorUnits, currency).Value;
            items.Add(new LedgerSettlementItem(row.ProviderTransactionId, row.PaymentIntentId, opType, amount));
        }

        return items;
    }

    public async Task<ReconciliationRunDto?> GetByDateAsync(
        DateOnly reportDate,
        string providerName,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        string normalizedProvider = providerName.Trim().ToLowerInvariant();
        string normalizedCurrency = currencyCode.Trim().ToUpperInvariant();

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        RunRow? run = await connection
            .QuerySingleOrDefaultAsync<RunRow>(new CommandDefinition(
                GetRunSql,
                new
                {
                    ReportDate = reportDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ProviderName = normalizedProvider,
                    CurrencyCode = normalizedCurrency,
                },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        if (run is null)
        {
            return null;
        }

        List<DiscrepancyRow> discrepancyRows = [.. await connection
            .QueryAsync<DiscrepancyRow>(new CommandDefinition(
                GetDiscrepanciesSql,
                new { run.ReconciliationRunId },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false)];

        List<ReconciliationDiscrepancyDto> discrepancies = [.. discrepancyRows.Select(d => new ReconciliationDiscrepancyDto(
            d.DiscrepancyId,
            d.Type,
            d.ProviderTransactionId,
            d.PaymentIntentId,
            d.OperationType,
            d.ExpectedLedgerMinorUnits,
            d.ProviderReportedMinorUnits,
            d.DifferenceMinorUnits,
            d.CurrencyCode,
            d.Description))];

        return new ReconciliationRunDto(
            run.ReconciliationRunId,
            DateOnly.FromDateTime(run.ReportDate),
            run.ProviderName,
            run.CurrencyCode,
            run.Status,
            run.LedgerItemCount,
            run.ProviderItemCount,
            run.LedgerNetMinorUnits,
            run.ProviderNetMinorUnits,
            run.ExecutedAt.ToUniversalTime(),
            discrepancies);
    }

    private sealed class LedgerCashMovementRow
    {
        public string ProviderTransactionId { get; init; } = string.Empty;

        public Guid PaymentIntentId { get; init; }

        public string OperationType { get; init; } = string.Empty;

        public long AmountMinorUnits { get; init; }
    }

    private sealed class RunRow
    {
        public Guid ReconciliationRunId { get; init; }

        public DateTime ReportDate { get; init; }

        public string ProviderName { get; init; } = string.Empty;

        public string CurrencyCode { get; init; } = string.Empty;

        public string Status { get; init; } = string.Empty;

        public int LedgerItemCount { get; init; }

        public int ProviderItemCount { get; init; }

        public long LedgerNetMinorUnits { get; init; }

        public long ProviderNetMinorUnits { get; init; }

        public DateTimeOffset ExecutedAt { get; init; }
    }

    private sealed class DiscrepancyRow
    {
        public Guid DiscrepancyId { get; init; }

        public string Type { get; init; } = string.Empty;

        public string ProviderTransactionId { get; init; } = string.Empty;

        public Guid? PaymentIntentId { get; init; }

        public string OperationType { get; init; } = string.Empty;

        public long ExpectedLedgerMinorUnits { get; init; }

        public long ProviderReportedMinorUnits { get; init; }

        public long DifferenceMinorUnits { get; init; }

        public string CurrencyCode { get; init; } = string.Empty;

        public string Description { get; init; } = string.Empty;
    }
}
