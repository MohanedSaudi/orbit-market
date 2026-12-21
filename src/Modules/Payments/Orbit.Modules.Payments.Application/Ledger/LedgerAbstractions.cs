using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Application.Ledger;

internal sealed record SettlementLedgerAccounts(
    LedgerAccountId EscrowId,
    LedgerAccountId CommissionRevenueId,
    LedgerAccountId VendorPayableId);

internal interface ISettlementLedgerAccountProvider
{
    Task<SettlementLedgerAccounts> GetSettlementAccountsAsync(
        Guid vendorId,
        Currency currency,
        CancellationToken cancellationToken);
}

internal sealed record AdLedgerAccounts(
    LedgerAccountId PlatformCashId,
    LedgerAccountId AdWalletLiabilityId,
    LedgerAccountId AdRevenueId);

internal interface IAdLedgerAccountProvider
{
    Task<AdLedgerAccounts> GetAdAccountsAsync(
        Guid storeId,
        Currency currency,
        CancellationToken cancellationToken);
}

internal sealed record AccountStatementLineDto(
    Guid JournalEntryId,
    Guid JournalLineId,
    DateTimeOffset PostedAt,
    string ReferenceType,
    string ReferenceId,
    string Description,
    string? Memo,
    long DebitMinorUnits,
    long CreditMinorUnits,
    long RunningBalanceMinorUnits);

internal sealed record AccountStatementDto(
    Guid LedgerAccountId,
    string AccountCode,
    string AccountName,
    string AccountType,
    string CurrencyCode,
    DateTimeOffset? FromUtc,
    DateTimeOffset? ToUtc,
    long OpeningBalanceMinorUnits,
    long ClosingBalanceMinorUnits,
    long TotalDebitsMinorUnits,
    long TotalCreditsMinorUnits,
    bool HasMore,
    IReadOnlyList<AccountStatementLineDto> Lines);

internal interface ILedgerReadRepository
{
    Task<VendorBalanceDto?> GetVendorBalanceAsync(
        Guid vendorId,
        string currencyCode,
        DateTimeOffset asOfUtc,
        CancellationToken cancellationToken);

    Task<AccountStatementDto?> GetAccountStatementAsync(
        Guid ledgerAccountId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        DateTimeOffset? cursorPostedAt,
        Guid? cursorLineId,
        CancellationToken cancellationToken);

    Task<TrialBalanceDto> GetTrialBalanceAsync(
        DateTimeOffset asOfUtc,
        string currencyCode,
        CancellationToken cancellationToken);
}
