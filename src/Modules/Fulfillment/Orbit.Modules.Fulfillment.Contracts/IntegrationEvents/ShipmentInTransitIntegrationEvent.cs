namespace Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;

public sealed record ShipmentInTransitIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ShipmentId,
    Guid SubOrderId,
    string CarrierCode,
    string TrackingNumber,
    string? Location);
