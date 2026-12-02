using System.Data;
using System.Data.Common;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Ledger;

internal sealed class PlatformLedgerAccountProvider(
    ILedgerAccountRepository ledgerAccountRepository,
    PaymentsDbContext dbContext,
    TimeProvider timeProvider) : IPlatformLedgerAccountProvider
{
    private const string InsertIfMissingSql = """
        INSERT INTO payments.ledger_accounts (
            id,
            code,
            name,
            account_type,
            currency_code,
            owner_id,
            created_at)
        VALUES (
            @Id,
            @Code,
            @Name,
            @AccountType,
            @CurrencyCode,
            NULL,
            @CreatedAt)
        ON CONFLICT (code) DO NOTHING;
        """;

    private const string SelectIdByCodeSql = """
        SELECT id
        FROM payments.ledger_accounts
        WHERE code = @Code;
        """;

    public async Task<PlatformLedgerAccounts> GetCaptureAndRefundAccountsAsync(
        Currency currency,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(currency);

        LedgerAccountId platformCashId = await EnsureAccountAsync(
            code: $"ASSET:PLATFORM_CASH:{currency.Code}",
            name: $"Platform Cash ({currency.Code})",
            accountType: AccountType.Asset,
            currency: currency,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        LedgerAccountId escrowId = await EnsureAccountAsync(
            code: $"LIABILITY:ESCROW:{currency.Code}",
            name: $"Buyer Escrow Liability ({currency.Code})",
            accountType: AccountType.Liability,
            currency: currency,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return new PlatformLedgerAccounts(platformCashId, escrowId);
    }

    private async Task<LedgerAccountId> EnsureAccountAsync(
        string code,
        string name,
        AccountType accountType,
        Currency currency,
        CancellationToken cancellationToken)
    {
        // Fast path: read-only lookup leaves hot platform ledger_accounts rows untouched (zero xmin updates).
        LedgerAccount? existing = await ledgerAccountRepository
            .GetByCodeAsync(code, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return existing.Id;
        }

        // Cold-start path: atomic ON CONFLICT DO NOTHING avoids races under concurrent first-time webhooks.
        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        DbTransaction? transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();
        LedgerAccountId candidateId = LedgerAccountId.New(timeProvider);

        await connection.ExecuteAsync(new CommandDefinition(
            commandText: InsertIfMissingSql,
            parameters: new
            {
                Id = candidateId.Value,
                Code = code,
                Name = name,
                AccountType = accountType.ToString(),
                CurrencyCode = currency.Code,
                CreatedAt = timeProvider.GetUtcNow(),
            },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        Guid resolvedId = await connection.QuerySingleAsync<Guid>(new CommandDefinition(
            commandText: SelectIdByCodeSql,
            parameters: new { Code = code },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return LedgerAccountId.From(resolvedId);
    }
}
