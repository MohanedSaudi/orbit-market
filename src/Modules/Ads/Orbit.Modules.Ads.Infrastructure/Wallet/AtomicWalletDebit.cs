using System.Data;
using System.Data.Common;
using System.Diagnostics;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Infrastructure.Wallet;

internal sealed class AtomicWalletDebit(
    AdsDbContext dbContext,
    TimeProvider timeProvider) : IAtomicWalletDebit
{
    internal const string ConditionalDebitSql = """
        UPDATE ads.ad_wallets
        SET balance_minor_units = balance_minor_units - @AmountMinorUnits,
            updated_at = @UpdatedAt
        WHERE store_id = @StoreId
          AND balance_currency = @CurrencyCode
          AND balance_minor_units >= @AmountMinorUnits
        RETURNING id AS WalletId,
                  store_id AS StoreId,
                  balance_minor_units AS BalanceAfterMinorUnits,
                  low_balance_threshold_minor_units AS LowBalanceThresholdMinorUnits,
                  balance_currency AS CurrencyCode;
        """;

    internal const string InsertWalletEntrySql = """
        INSERT INTO ads.wallet_entries (
            id,
            wallet_id,
            direction,
            kind,
            amount_minor_units,
            amount_currency,
            balance_after_minor_units,
            balance_after_currency,
            reference,
            occurred_at)
        VALUES (
            @EntryId,
            @WalletId,
            @Direction,
            @Kind,
            @AmountMinorUnits,
            @CurrencyCode,
            @BalanceAfterMinorUnits,
            @CurrencyCode,
            @Reference,
            @OccurredAt);
        """;

    internal const string DiagnosticSql = """
        SELECT balance_minor_units AS BalanceMinorUnits,
               balance_currency AS CurrencyCode
        FROM ads.ad_wallets
        WHERE store_id = @StoreId
        LIMIT 1;
        """;

    public async Task<AtomicWalletDebitResult> TryDebitAsync(
        Guid storeId,
        Money amount,
        string reference,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(amount);

        if (amount.MinorUnits <= 0)
        {
            return AtomicWalletDebitResult.Failure(WalletErrors.NonPositiveAmount);
        }

        string trimmedRef = (reference ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedRef) || trimmedRef.Length > WalletEntry.MaxReferenceLength)
        {
            return AtomicWalletDebitResult.Failure(WalletErrors.InvalidReference);
        }

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.atomic_wallet.debit");
        activity?.SetTag("orbit.ads.store_id", storeId);

        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        DbTransaction? transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();
        DateTimeOffset now = timeProvider.GetUtcNow();

        WalletDebitRow? row = await connection.QuerySingleOrDefaultAsync<WalletDebitRow>(
            new CommandDefinition(
                commandText: ConditionalDebitSql,
                parameters: new
                {
                    StoreId = storeId,
                    AmountMinorUnits = amount.MinorUnits,
                    CurrencyCode = amount.Currency.Code,
                    UpdatedAt = now.ToUniversalTime(),
                },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (row is not null)
        {
            await connection.ExecuteAsync(
                new CommandDefinition(
                    commandText: InsertWalletEntrySql,
                    parameters: new
                    {
                        EntryId = WalletEntryId.New(timeProvider).Value,
                        WalletId = row.WalletId,
                        Direction = nameof(WalletEntryDirection.Debit),
                        Kind = nameof(WalletEntryKind.ClickCharge),
                        AmountMinorUnits = amount.MinorUnits,
                        CurrencyCode = amount.Currency.Code,
                        BalanceAfterMinorUnits = row.BalanceAfterMinorUnits,
                        Reference = trimmedRef,
                        OccurredAt = now.ToUniversalTime(),
                    },
                    transaction: transaction,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);

            bool lowBalanceTriggered = row.LowBalanceThresholdMinorUnits > 0
                && row.BalanceAfterMinorUnits <= row.LowBalanceThresholdMinorUnits;

            return AtomicWalletDebitResult.Success(
                AdWalletId.From(row.WalletId),
                row.StoreId,
                row.BalanceAfterMinorUnits,
                row.LowBalanceThresholdMinorUnits,
                Currency.FromCode(row.CurrencyCode).Value,
                lowBalanceTriggered);
        }

        WalletDiagnosticRow? diagnostic = await connection.QuerySingleOrDefaultAsync<WalletDiagnosticRow>(
            new CommandDefinition(
                commandText: DiagnosticSql,
                parameters: new { StoreId = storeId },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        Error error = ClassifyFailure(diagnostic, amount.Currency.Code);
        activity?.SetTag("orbit.ads.wallet_failure_code", error.Code);
        return AtomicWalletDebitResult.Failure(error);
    }

    private static Error ClassifyFailure(WalletDiagnosticRow? diagnostic, string currencyCode)
    {
        if (diagnostic is null)
        {
            return WalletErrors.NotFound;
        }

        if (!string.Equals(diagnostic.CurrencyCode, currencyCode, StringComparison.OrdinalIgnoreCase))
        {
            return WalletErrors.CurrencyMismatch;
        }

        return WalletErrors.InsufficientBalance;
    }

    private sealed class WalletDebitRow
    {
        public Guid WalletId { get; init; }

        public Guid StoreId { get; init; }

        public long BalanceAfterMinorUnits { get; init; }

        public long LowBalanceThresholdMinorUnits { get; init; }

        public string CurrencyCode { get; init; } = string.Empty;
    }

    private sealed class WalletDiagnosticRow
    {
        public long BalanceMinorUnits { get; init; }

        public string CurrencyCode { get; init; } = string.Empty;
    }
}
