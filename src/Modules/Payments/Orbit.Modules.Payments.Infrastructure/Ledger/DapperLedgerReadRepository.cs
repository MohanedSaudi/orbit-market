using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Infrastructure.Ledger;

internal sealed class DapperLedgerReadRepository(IDbConnectionFactory connectionFactory) : ILedgerReadRepository
{
    private const string VendorBalanceSql = """
        SELECT
            la.id AS LedgerAccountId,
            COALESCE(
                SUM(CASE WHEN je.id IS NOT NULL THEN jl.credit_minor_units - jl.debit_minor_units ELSE 0 END),
                0
            )::bigint AS AvailableMinorUnits
        FROM payments.ledger_accounts la
        LEFT JOIN payments.journal_lines jl ON jl.ledger_account_id = la.id
        LEFT JOIN payments.journal_entries je ON je.id = jl.journal_entry_id AND je.posted_at <= @AsOfUtc
        WHERE la.code = @VendorPayableCode
          AND la.owner_id = @VendorId
          AND la.currency_code = @CurrencyCode
        GROUP BY la.id;
        """;

    private const string AccountHeaderSql = """
        SELECT
            id AS LedgerAccountId,
            code AS AccountCode,
            name AS AccountName,
            account_type AS AccountType,
            currency_code AS CurrencyCode
        FROM payments.ledger_accounts
        WHERE id = @LedgerAccountId;
        """;

    private const string OpeningBalanceSql = """
        SELECT COALESCE(SUM(jl.debit_minor_units - jl.credit_minor_units), 0)::bigint
        FROM payments.journal_lines jl
        INNER JOIN payments.journal_entries je ON je.id = jl.journal_entry_id
        WHERE jl.ledger_account_id = @LedgerAccountId
          AND je.posted_at < @FromUtc;
        """;

    private const string WindowTotalsSql = """
        SELECT
            COALESCE(SUM(jl.debit_minor_units), 0)::bigint AS TotalDebitsMinorUnits,
            COALESCE(SUM(jl.credit_minor_units), 0)::bigint AS TotalCreditsMinorUnits
        FROM payments.journal_lines jl
        INNER JOIN payments.journal_entries je ON je.id = jl.journal_entry_id
        WHERE jl.ledger_account_id = @LedgerAccountId
          AND (CAST(@FromUtc AS timestamptz) IS NULL OR je.posted_at >= CAST(@FromUtc AS timestamptz))
          AND (CAST(@ToUtc AS timestamptz) IS NULL OR je.posted_at <= CAST(@ToUtc AS timestamptz));
        """;

    private const string StatementLinesSql = """
        WITH ordered_lines AS (
            SELECT
                je.id AS JournalEntryId,
                jl.id AS JournalLineId,
                je.posted_at AS PostedAt,
                je.reference_type AS ReferenceType,
                je.reference_id AS ReferenceId,
                je.description AS Description,
                jl.memo AS Memo,
                jl.debit_minor_units AS DebitMinorUnits,
                jl.credit_minor_units AS CreditMinorUnits,
                SUM(jl.debit_minor_units - jl.credit_minor_units)
                    OVER (ORDER BY je.posted_at ASC, jl.id ASC ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW)::bigint AS CumulativeNetDebit
            FROM payments.journal_lines jl
            INNER JOIN payments.journal_entries je ON je.id = jl.journal_entry_id
            WHERE jl.ledger_account_id = @LedgerAccountId
              AND (CAST(@FromUtc AS timestamptz) IS NULL OR je.posted_at >= CAST(@FromUtc AS timestamptz))
              AND (CAST(@ToUtc AS timestamptz) IS NULL OR je.posted_at <= CAST(@ToUtc AS timestamptz))
        )
        SELECT
            JournalEntryId,
            JournalLineId,
            PostedAt,
            ReferenceType,
            ReferenceId,
            Description,
            Memo,
            DebitMinorUnits,
            CreditMinorUnits,
            CumulativeNetDebit
        FROM ordered_lines
        WHERE (CAST(@CursorPostedAt AS timestamptz) IS NULL
               OR (PostedAt, JournalLineId) > (CAST(@CursorPostedAt AS timestamptz), CAST(@CursorLineId AS uuid)))
        ORDER BY PostedAt ASC, JournalLineId ASC
        LIMIT @FetchLimit;
        """;

    private const string TrialBalanceSql = """
        SELECT
            la.id AS LedgerAccountId,
            la.code AS AccountCode,
            la.name AS AccountName,
            la.account_type AS AccountType,
            COALESCE(SUM(jl.debit_minor_units), 0)::bigint AS TotalDebitsMinorUnits,
            COALESCE(SUM(jl.credit_minor_units), 0)::bigint AS TotalCreditsMinorUnits
        FROM payments.ledger_accounts la
        INNER JOIN payments.journal_lines jl ON jl.ledger_account_id = la.id
        INNER JOIN payments.journal_entries je ON je.id = jl.journal_entry_id
        WHERE la.currency_code = @CurrencyCode
          AND je.posted_at <= @AsOfUtc
        GROUP BY la.id, la.code, la.name, la.account_type
        ORDER BY la.code ASC;
        """;

    public async Task<VendorBalanceDto?> GetVendorBalanceAsync(
        Guid vendorId,
        string currencyCode,
        DateTimeOffset asOfUtc,
        CancellationToken cancellationToken)
    {
        string normalizedCurrency = currencyCode.Trim().ToUpperInvariant();
        string vendorCode = PlatformLedgerAccountProvider.VendorPayableCode(vendorId, normalizedCurrency);

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        VendorBalanceRow? row = await connection
            .QuerySingleOrDefaultAsync<VendorBalanceRow>(new CommandDefinition(
                VendorBalanceSql,
                new
                {
                    VendorPayableCode = vendorCode,
                    VendorId = vendorId,
                    CurrencyCode = normalizedCurrency,
                    AsOfUtc = asOfUtc.ToUniversalTime(),
                },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        return new VendorBalanceDto(
            vendorId,
            normalizedCurrency,
            row.AvailableMinorUnits,
            EscrowHeldMinorUnits: 0L,
            asOfUtc.ToUniversalTime());
    }

    public async Task<AccountStatementDto?> GetAccountStatementAsync(
        Guid ledgerAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        DateTimeOffset? cursorPostedAt,
        Guid? cursorLineId,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        AccountHeaderRow? header = await connection
            .QuerySingleOrDefaultAsync<AccountHeaderRow>(new CommandDefinition(
                AccountHeaderSql,
                new { LedgerAccountId = ledgerAccountId },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        if (header is null)
        {
            return null;
        }

        int normalSign = header.AccountType is "Asset" or "Expense" ? 1 : -1;

        long openingBalance = 0;
        if (fromUtc.HasValue)
        {
            long rawOpening = await connection
                .ExecuteScalarAsync<long>(new CommandDefinition(
                    OpeningBalanceSql,
                    new { LedgerAccountId = ledgerAccountId, FromUtc = fromUtc.Value.ToUniversalTime() },
                    cancellationToken: cancellationToken))
                .ConfigureAwait(false);
            openingBalance = normalSign * rawOpening;
        }

        WindowTotalsRow totals = await connection
            .QuerySingleAsync<WindowTotalsRow>(new CommandDefinition(
                WindowTotalsSql,
                new
                {
                    LedgerAccountId = ledgerAccountId,
                    FromUtc = fromUtc?.ToUniversalTime(),
                    ToUtc = toUtc?.ToUniversalTime(),
                },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        long closingBalance = openingBalance + (normalSign * (totals.TotalDebitsMinorUnits - totals.TotalCreditsMinorUnits));

        List<StatementLineRow> rows = [.. await connection
            .QueryAsync<StatementLineRow>(new CommandDefinition(
                StatementLinesSql,
                new
                {
                    LedgerAccountId = ledgerAccountId,
                    FromUtc = fromUtc?.ToUniversalTime(),
                    ToUtc = toUtc?.ToUniversalTime(),
                    CursorPostedAt = cursorPostedAt?.ToUniversalTime(),
                    CursorLineId = cursorLineId,
                    FetchLimit = limit + 1,
                },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false)];

        bool hasMore = rows.Count > limit;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        List<AccountStatementLineDto> lines = new(rows.Count);
        foreach (StatementLineRow r in rows)
        {
            lines.Add(new AccountStatementLineDto(
                r.JournalEntryId,
                r.JournalLineId,
                r.PostedAt.ToUniversalTime(),
                r.ReferenceType,
                r.ReferenceId,
                r.Description,
                r.Memo,
                r.DebitMinorUnits,
                r.CreditMinorUnits,
                openingBalance + (normalSign * r.CumulativeNetDebit)));
        }

        return new AccountStatementDto(
            header.LedgerAccountId,
            header.AccountCode,
            header.AccountName,
            header.AccountType,
            header.CurrencyCode,
            fromUtc?.ToUniversalTime(),
            toUtc?.ToUniversalTime(),
            openingBalance,
            closingBalance,
            totals.TotalDebitsMinorUnits,
            totals.TotalCreditsMinorUnits,
            hasMore,
            lines);
    }

    public async Task<TrialBalanceDto> GetTrialBalanceAsync(
        DateTimeOffset asOfUtc,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        string normalizedCurrency = currencyCode.Trim().ToUpperInvariant();
        DateTimeOffset utcAsOf = asOfUtc.ToUniversalTime();

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        List<TrialBalanceLineRow> rows = [.. await connection
            .QueryAsync<TrialBalanceLineRow>(new CommandDefinition(
                TrialBalanceSql,
                new { CurrencyCode = normalizedCurrency, AsOfUtc = utcAsOf },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false)];

        List<TrialBalanceLineDto> lines = new(rows.Count);
        long totalDebits = 0;
        long totalCredits = 0;
        foreach (TrialBalanceLineRow row in rows)
        {
            totalDebits += row.TotalDebitsMinorUnits;
            totalCredits += row.TotalCreditsMinorUnits;
            lines.Add(new TrialBalanceLineDto(
                row.LedgerAccountId,
                row.AccountCode,
                row.AccountName,
                row.AccountType,
                row.TotalDebitsMinorUnits,
                row.TotalCreditsMinorUnits));
        }

        return new TrialBalanceDto(
            utcAsOf,
            normalizedCurrency,
            totalDebits,
            totalCredits,
            lines);
    }

    private sealed class TrialBalanceLineRow
    {
        public Guid LedgerAccountId { get; init; }

        public string AccountCode { get; init; } = string.Empty;

        public string AccountName { get; init; } = string.Empty;

        public string AccountType { get; init; } = string.Empty;

        public long TotalDebitsMinorUnits { get; init; }

        public long TotalCreditsMinorUnits { get; init; }
    }

    private sealed class VendorBalanceRow
    {
        public Guid LedgerAccountId { get; init; }

        public long AvailableMinorUnits { get; init; }
    }

    private sealed class AccountHeaderRow
    {
        public Guid LedgerAccountId { get; init; }

        public string AccountCode { get; init; } = string.Empty;

        public string AccountName { get; init; } = string.Empty;

        public string AccountType { get; init; } = string.Empty;

        public string CurrencyCode { get; init; } = string.Empty;
    }

    private sealed class WindowTotalsRow
    {
        public long TotalDebitsMinorUnits { get; init; }

        public long TotalCreditsMinorUnits { get; init; }
    }

    private sealed class StatementLineRow
    {
        public Guid JournalEntryId { get; init; }

        public Guid JournalLineId { get; init; }

        public DateTimeOffset PostedAt { get; init; }

        public string ReferenceType { get; init; } = string.Empty;

        public string ReferenceId { get; init; } = string.Empty;

        public string Description { get; init; } = string.Empty;

        public string? Memo { get; init; }

        public long DebitMinorUnits { get; init; }

        public long CreditMinorUnits { get; init; }

        public long CumulativeNetDebit { get; init; }
    }
}
