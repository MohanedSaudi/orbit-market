namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public sealed record ChargebackOpenedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ChargebackId,
    Guid PaymentIntentId,
    Guid OrderGroupId,
    Guid SubOrderId,
    Guid VendorId,
    long DisputedAmountMinorUnits,
    string CurrencyCode,
    string ProviderName,
    string ProviderDisputeId,
    string ReasonCode,
    string Reason);
