namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record RefundIssuedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PaymentIntentId,
    Guid OrderGroupId,
    Guid BuyerId,
    long RefundAmountMinorUnits,
    long TotalRefundedAmountMinorUnits,
    string CurrencyCode,
    string Reason,
    string? ProviderName,
    string? ProviderTransactionId);
