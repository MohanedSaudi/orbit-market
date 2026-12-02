namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record PaymentCapturedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PaymentIntentId,
    Guid OrderGroupId,
    Guid BuyerId,
    long CapturedAmountMinorUnits,
    long TotalCapturedAmountMinorUnits,
    string CurrencyCode,
    string ProviderName,
    string ProviderTransactionId);
