namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record AdTopUpPaidIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid TopUpId,
    Guid StoreId,
    long AmountMinorUnits,
    string CurrencyCode,
    Guid PaymentIntentId);
