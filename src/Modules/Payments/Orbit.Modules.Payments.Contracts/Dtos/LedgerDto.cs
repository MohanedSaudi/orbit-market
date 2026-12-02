namespace Orbit.Modules.Payments.Contracts.Dtos;

public sealed record LedgerAccountDto(
    Guid LedgerAccountId,
    string Code,
    string Name,
    string AccountType,
    string CurrencyCode,
    Guid? OwnerId,
    DateTimeOffset CreatedAt);

public sealed record TrialBalanceLineDto(
    Guid LedgerAccountId,
    string AccountCode,
    string AccountName,
    string AccountType,
    long TotalDebitsMinorUnits,
    long TotalCreditsMinorUnits);

public sealed record TrialBalanceDto(
    DateTimeOffset AsOfUtc,
    string CurrencyCode,
    long TotalDebitsMinorUnits,
    long TotalCreditsMinorUnits,
    IReadOnlyList<TrialBalanceLineDto> Lines);

public sealed record VendorBalanceDto(
    Guid VendorId,
    string CurrencyCode,
    long AvailableMinorUnits,
    long EscrowHeldMinorUnits,
    DateTimeOffset AsOfUtc);
