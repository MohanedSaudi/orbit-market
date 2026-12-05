namespace Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;

public sealed record ShipmentDeliveredIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ShipmentId,
    Guid SubOrderId,
    string CarrierCode,
    string TrackingNumber,
    DateTimeOffset DeliveredAt);
