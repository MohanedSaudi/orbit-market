using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Payouts;

namespace Orbit.Modules.Payments.Infrastructure.Payouts;

internal sealed class DapperPayoutReadRepository(IDbConnectionFactory connectionFactory) : IPayoutReadRepository
{
    private const string ManualPayoutCandidatesSql = """
        SELECT
            la.owner_id AS VendorId,
            (COALESCE(SUM(jl.credit_minor_units - jl.debit_minor_units), 0) - COALESCE(reserved.reserved_minor_units, 0))::bigint AS AvailableMinorUnits,
            la.currency_code AS CurrencyCode,
            vba.currency_code AS BankAccountCurrencyCode,
            vba.account_holder_name AS AccountHolderName,
            vba.bank_name AS BankName,
            vba.iban AS Iban,
            vba.swift_bic AS SwiftBic,
            vba.cooling_off_until AS CoolingOffUntil,
            COALESCE(vph.is_held, FALSE) AS IsPayoutHeld
        FROM payments.ledger_accounts la
        INNER JOIN payments.journal_lines jl ON jl.ledger_account_id = la.id
        INNER JOIN payments.journal_entries je ON je.id = jl.journal_entry_id
        LEFT JOIN payments.vendor_bank_accounts vba ON vba.vendor_id = la.owner_id
        LEFT JOIN payments.vendor_payout_holds vph ON vph.vendor_id = la.owner_id
        LEFT JOIN (
            SELECT
                pl.vendor_id,
                pl.amount_currency_code AS currency_code,
                COALESCE(SUM(pl.amount_minor_units), 0)::bigint AS reserved_minor_units
            FROM payments.payout_lines pl
            INNER JOIN payments.payout_batches pb ON pb.id = pl.payout_batch_id
            WHERE pl.status = 'Pending'
              AND pb.status IN ('Built', 'Reviewed', 'Approved', 'Sending')
              AND pb.currency_code = @CurrencyCode
            GROUP BY pl.vendor_id, pl.amount_currency_code
        ) reserved ON reserved.vendor_id = la.owner_id AND reserved.currency_code = la.currency_code
        WHERE la.account_type = 'Liability'
          AND la.owner_id IS NOT NULL
          AND la.code LIKE 'LIABILITY:VENDOR_PAYABLE:%'
          AND la.currency_code = @CurrencyCode
          AND je.posted_at <= @AsOfUtc
        GROUP BY
            la.owner_id,
            la.currency_code,
            vba.currency_code,
            vba.account_holder_name,
            vba.bank_name,
            vba.iban,
            vba.swift_bic,
            vba.cooling_off_until,
            vph.is_held,
            reserved.reserved_minor_units
        HAVING (COALESCE(SUM(jl.credit_minor_units - jl.debit_minor_units), 0) - COALESCE(reserved.reserved_minor_units, 0)) > 0
        ORDER BY la.owner_id ASC;
        """;

    public async Task<IReadOnlyList<VendorPayoutExportCandidate>> GetManualPayoutExportCandidatesAsync(
        string currencyCode,
        DateTimeOffset asOfUtc,
        CancellationToken cancellationToken)
    {
        string normalizedCurrency = currencyCode.Trim().ToUpperInvariant();
        DateTimeOffset utcAsOf = asOfUtc.ToUniversalTime();

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<CandidateRow> rows = await connection
            .QueryAsync<CandidateRow>(new CommandDefinition(
                ManualPayoutCandidatesSql,
                new { CurrencyCode = normalizedCurrency, AsOfUtc = utcAsOf },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        List<VendorPayoutExportCandidate> result = [];
        foreach (CandidateRow row in rows)
        {
            result.Add(new VendorPayoutExportCandidate(
                row.VendorId,
                row.AvailableMinorUnits,
                row.CurrencyCode,
                row.BankAccountCurrencyCode,
                row.AccountHolderName,
                row.BankName,
                row.Iban,
                row.SwiftBic,
                row.CoolingOffUntil,
                row.IsPayoutHeld));
        }

        return result;
    }

    private sealed class CandidateRow
    {
        public Guid VendorId { get; init; }

        public long AvailableMinorUnits { get; init; }

        public string CurrencyCode { get; init; } = string.Empty;

        public string? BankAccountCurrencyCode { get; init; }

        public string? AccountHolderName { get; init; }

        public string? BankName { get; init; }

        public string? Iban { get; init; }

        public string? SwiftBic { get; init; }

        public DateTimeOffset? CoolingOffUntil { get; init; }

        public bool IsPayoutHeld { get; init; }
    }
}
