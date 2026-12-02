namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record PaymentFailedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PaymentIntentId,
    Guid OrderGroupId,
    Guid BuyerId,
    string Reason,
    string? ProviderName,
    string? ProviderTransactionId);
