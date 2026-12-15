namespace Orbit.Modules.Payments.Contracts.Dtos;

public sealed record PayoutLineDto(
    Guid Id,
    Guid VendorId,
    Guid BankAccountId,
    string MaskedIban,
    long AmountMinorUnits,
    string CurrencyCode,
    string LineIdempotencyKey,
    string Status,
    string? BankTransferReference,
    Guid? LedgerJournalEntryId,
    string? FailureReason,
    DateTimeOffset? ProcessedAt);

public sealed record SkippedPayoutVendorDto(
    Guid VendorId,
    long AvailableBalanceMinorUnits,
    string CurrencyCode,
    string Reason);

public sealed record PayoutBatchDto(
    Guid Id,
    string IdempotencyKey,
    string CurrencyCode,
    long TotalAmountMinorUnits,
    string Status,
    Guid? BuiltBy,
    DateTimeOffset BuiltAt,
    Guid? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    Guid? ApprovedBy,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset? SendingStartedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<PayoutLineDto> Lines);
