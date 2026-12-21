using System.Data;
using System.Data.Common;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Disputes;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Ledger;

internal sealed class PlatformLedgerAccountProvider(
    ILedgerAccountRepository ledgerAccountRepository,
    PaymentsDbContext dbContext,
    TimeProvider timeProvider)
    : IPlatformLedgerAccountProvider,
      ISettlementLedgerAccountProvider,
      IDisputeLedgerAccountProvider,
      IPayoutLedgerAccountProvider,
      IAdLedgerAccountProvider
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
            @OwnerId,
            @CreatedAt)
        ON CONFLICT (code) DO NOTHING;
        """;

    private const string SelectIdByCodeSql = """
        SELECT id
        FROM payments.ledger_accounts
        WHERE code = @Code;
        """;

    public static string PlatformCashCode(string currencyCode) =>
        $"ASSET:PLATFORM_CASH:{currencyCode.Trim()}".ToUpperInvariant();

    public static string EscrowCode(string currencyCode) =>
        $"LIABILITY:ESCROW:{currencyCode.Trim()}".ToUpperInvariant();

    public static string CommissionRevenueCode(string currencyCode) =>
        $"REVENUE:COMMISSION:{currencyCode.Trim()}".ToUpperInvariant();

    public static string VendorPayableCode(Guid vendorId, string currencyCode) =>
        $"LIABILITY:VENDOR_PAYABLE:{vendorId:N}:{currencyCode.Trim()}".ToUpperInvariant();

    public static string ChargebackHoldCode(string currencyCode) =>
        $"LIABILITY:CHARGEBACK_HOLD:{currencyCode.Trim()}".ToUpperInvariant();

    public static string GoodwillExpenseCode(string currencyCode) =>
        $"EXPENSE:GOODWILL_REFUND:{currencyCode.Trim()}".ToUpperInvariant();

    public static string ProviderClearingCode(string currencyCode) =>
        $"LIABILITY:PROVIDER_CLEARING:{currencyCode.Trim()}".ToUpperInvariant();

    public static string AdWalletLiabilityCode(Guid storeId, string currencyCode) =>
        $"LIABILITY:AD_WALLET:{storeId:N}:{currencyCode.Trim()}".ToUpperInvariant();

    public static string AdRevenueCode(string currencyCode) =>
        $"REVENUE:AD:{currencyCode.Trim()}".ToUpperInvariant();

    public async Task<PlatformLedgerAccounts> GetCaptureAndRefundAccountsAsync(
        Currency currency,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(currency);

        LedgerAccountId platformCashId = await EnsureAccountAsync(
            code: PlatformCashCode(currency.Code),
            name: $"Platform Cash ({currency.Code})",
            accountType: AccountType.Asset,
            currency: currency,
            ownerId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        LedgerAccountId escrowId = await EnsureAccountAsync(
            code: EscrowCode(currency.Code),
            name: $"Buyer Escrow Liability ({currency.Code})",
            accountType: AccountType.Liability,
            currency: currency,
            ownerId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return new PlatformLedgerAccounts(platformCashId, escrowId);
    }

    public async Task<SettlementLedgerAccounts> GetSettlementAccountsAsync(
        Guid vendorId,
        Currency currency,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(currency);
        if (vendorId == Guid.Empty)
        {
            throw new ArgumentException("Vendor identifier cannot be empty.", nameof(vendorId));
        }

        LedgerAccountId escrowId = await EnsureAccountAsync(
            code: EscrowCode(currency.Code),
            name: $"Buyer Escrow Liability ({currency.Code})",
            accountType: AccountType.Liability,
            currency: currency,
            ownerId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        LedgerAccountId commissionRevenueId = await EnsureAccountAsync(
            code: CommissionRevenueCode(currency.Code),
            name: $"Platform Commission Revenue ({currency.Code})",
            accountType: AccountType.Revenue,
            currency: currency,
            ownerId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        LedgerAccountId vendorPayableId = await EnsureAccountAsync(
            code: VendorPayableCode(vendorId, currency.Code),
            name: $"Vendor Payable {vendorId:D} ({currency.Code})",
            accountType: AccountType.Liability,
            currency: currency,
            ownerId: vendorId,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return new SettlementLedgerAccounts(escrowId, commissionRevenueId, vendorPayableId);
    }

    public async Task<DisputeLedgerAccounts> GetDisputeAccountsAsync(
        Guid vendorId,
        Currency currency,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(currency);
        if (vendorId == Guid.Empty)
        {
            throw new ArgumentException("Vendor identifier cannot be empty.", nameof(vendorId));
        }

        LedgerAccountId platformCashId = await EnsureAccountAsync(
            code: PlatformCashCode(currency.Code),
            name: $"Platform Cash ({currency.Code})",
            accountType: AccountType.Asset,
            currency: currency,
            ownerId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        LedgerAccountId vendorPayableId = await EnsureAccountAsync(
            code: VendorPayableCode(vendorId, currency.Code),
            name: $"Vendor Payable {vendorId:D} ({currency.Code})",
            accountType: AccountType.Liability,
            currency: currency,
            ownerId: vendorId,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        LedgerAccountId chargebackHoldId = await EnsureAccountAsync(
            code: ChargebackHoldCode(currency.Code),
            name: $"Chargeback Dispute Hold Liability ({currency.Code})",
            accountType: AccountType.Liability,
            currency: currency,
            ownerId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        LedgerAccountId goodwillExpenseId = await EnsureAccountAsync(
            code: GoodwillExpenseCode(currency.Code),
            name: $"Platform Goodwill Refund Expense ({currency.Code})",
            accountType: AccountType.Expense,
            currency: currency,
            ownerId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return new DisputeLedgerAccounts(platformCashId, vendorPayableId, chargebackHoldId, goodwillExpenseId);
    }

    public async Task<PayoutLedgerAccounts> GetPayoutAccountsAsync(
        Guid vendorId,
        Currency currency,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(currency);
        if (vendorId == Guid.Empty)
        {
            throw new ArgumentException("Vendor identifier cannot be empty.", nameof(vendorId));
        }

        LedgerAccountId vendorPayableId = await EnsureAccountAsync(
            code: VendorPayableCode(vendorId, currency.Code),
            name: $"Vendor Payable {vendorId:D} ({currency.Code})",
            accountType: AccountType.Liability,
            currency: currency,
            ownerId: vendorId,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        LedgerAccountId providerClearingId = await EnsureAccountAsync(
            code: ProviderClearingCode(currency.Code),
            name: $"Bank Payout Provider Clearing ({currency.Code})",
            accountType: AccountType.Liability,
            currency: currency,
            ownerId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return new PayoutLedgerAccounts(vendorPayableId, providerClearingId);
    }

    public async Task<AdLedgerAccounts> GetAdAccountsAsync(
        Guid storeId,
        Currency currency,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(currency);
        if (storeId == Guid.Empty)
        {
            throw new ArgumentException("Store identifier cannot be empty.", nameof(storeId));
        }

        LedgerAccountId platformCashId = await EnsureAccountAsync(
            code: PlatformCashCode(currency.Code),
            name: $"Platform Cash ({currency.Code})",
            accountType: AccountType.Asset,
            currency: currency,
            ownerId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        LedgerAccountId adWalletLiabilityId = await EnsureAccountAsync(
            code: AdWalletLiabilityCode(storeId, currency.Code),
            name: $"Ad Wallet Liability {storeId:D} ({currency.Code})",
            accountType: AccountType.Liability,
            currency: currency,
            ownerId: storeId,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        LedgerAccountId adRevenueId = await EnsureAccountAsync(
            code: AdRevenueCode(currency.Code),
            name: $"Platform Ad Revenue ({currency.Code})",
            accountType: AccountType.Revenue,
            currency: currency,
            ownerId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return new AdLedgerAccounts(platformCashId, adWalletLiabilityId, adRevenueId);
    }

    private async Task<LedgerAccountId> EnsureAccountAsync(
        string code,
        string name,
        AccountType accountType,
        Currency currency,
        Guid? ownerId,
        CancellationToken cancellationToken)
    {
        string normalizedCode = code.Trim().ToUpperInvariant();

        // Fast path: read-only lookup leaves hot platform ledger_accounts rows untouched (zero xmin updates).
        LedgerAccount? existing = await ledgerAccountRepository
            .GetByCodeAsync(normalizedCode, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return existing.Id;
        }

        // Cold-start path: atomic ON CONFLICT DO NOTHING avoids races under concurrent settlement/webhooks.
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
                Code = normalizedCode,
                Name = name,
                AccountType = accountType.ToString(),
                CurrencyCode = currency.Code,
                OwnerId = ownerId,
                CreatedAt = timeProvider.GetUtcNow(),
            },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        Guid resolvedId = await connection.QuerySingleAsync<Guid>(new CommandDefinition(
            commandText: SelectIdByCodeSql,
            parameters: new { Code = normalizedCode },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return LedgerAccountId.From(resolvedId);
    }
}
