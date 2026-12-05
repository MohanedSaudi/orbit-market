namespace Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;

public sealed record ReturnShipmentCreatedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    string CarrierCode,
    string TrackingNumber);
