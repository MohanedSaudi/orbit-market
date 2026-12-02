namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record PaymentAuthorizedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PaymentIntentId,
    Guid OrderGroupId,
    Guid BuyerId,
    long AuthorizedAmountMinorUnits,
    string CurrencyCode,
    string ProviderName,
    string ProviderTransactionId);
