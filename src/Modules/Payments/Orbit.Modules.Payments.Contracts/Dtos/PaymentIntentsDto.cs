namespace Orbit.Modules.Payments.Contracts.Dtos;

public sealed record InitiatePaymentRequestDto(
    Guid OrderGroupId,
    Guid BuyerId,
    long AmountMinorUnits,
    string CurrencyCode,
    string PaymentMethod,
    string IdempotencyKey);

public sealed record InitiatePaymentResultDto(
    bool Succeeded,
    Guid? PaymentIntentId,
    string? CaptureMode,
    string? ClientToken,
    string? RedirectUrl,
    string? ErrorCode,
    string? ErrorDescription);

public sealed record PaymentIntentDto(
    Guid PaymentIntentId,
    Guid OrderGroupId,
    Guid BuyerId,
    long AmountMinorUnits,
    long AuthorizedAmountMinorUnits,
    long CapturedAmountMinorUnits,
    long RefundedAmountMinorUnits,
    string CurrencyCode,
    string Status,
    string CaptureMode,
    string PaymentMethod,
    string? ProviderName,
    string? ProviderTransactionId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
