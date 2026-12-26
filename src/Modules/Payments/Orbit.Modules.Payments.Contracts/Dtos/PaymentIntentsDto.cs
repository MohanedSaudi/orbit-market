namespace Orbit.Modules.Payments.Contracts.Dtos;

public sealed record InitiatePaymentRequestDto(
    Guid OrderGroupId,
    Guid BuyerId,
    long AmountMinorUnits,
    string CurrencyCode,
    string PaymentMethod,
    string IdempotencyKey,
    string? Purpose = null,
    Guid? StoreId = null);

public sealed record InitiatePaymentResultDto(
    bool Succeeded,
    Guid? PaymentIntentId,
    string? CaptureMode,
    string? ClientToken,
    string? RedirectUrl,
    string? ErrorCode,
    string? ErrorDescription);

public sealed record CapturePaymentRequestDto(
    Guid PaymentIntentId,
    long AmountMinorUnits,
    string CurrencyCode,
    string IdempotencyKey);

public sealed record VoidAuthorizationRequestDto(
    Guid PaymentIntentId,
    string Reason,
    string IdempotencyKey);

public sealed record RefundPaymentRequestDto(
    Guid PaymentIntentId,
    long AmountMinorUnits,
    string CurrencyCode,
    string Reason,
    string IdempotencyKey);

public sealed record PaymentOperationResultDto(
    bool Succeeded,
    Guid? PaymentIntentId,
    string? Status,
    long CapturedAmountMinorUnits,
    long RefundedAmountMinorUnits,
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
