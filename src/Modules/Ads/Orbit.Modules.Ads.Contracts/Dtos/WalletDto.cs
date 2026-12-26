namespace Orbit.Modules.Ads.Contracts.Dtos;

public sealed record AdWalletDto(
    Guid WalletId,
    Guid StoreId,
    long BalanceMinorUnits,
    long LowBalanceThresholdMinorUnits,
    string CurrencyCode,
    DateTimeOffset UpdatedAt);

public sealed record WalletEntryDto(
    Guid EntryId,
    Guid WalletId,
    string Direction,
    string Kind,
    long AmountMinorUnits,
    long BalanceAfterMinorUnits,
    string CurrencyCode,
    string Reference,
    DateTimeOffset OccurredAt);

public sealed record AdWalletOverviewDto(
    AdWalletDto Wallet,
    IReadOnlyList<WalletEntryDto> Entries);
