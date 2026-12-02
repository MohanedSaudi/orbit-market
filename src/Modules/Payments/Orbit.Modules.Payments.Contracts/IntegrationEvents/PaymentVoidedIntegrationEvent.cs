namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record PaymentVoidedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PaymentIntentId,
    Guid OrderGroupId,
    Guid BuyerId,
    string Reason);
