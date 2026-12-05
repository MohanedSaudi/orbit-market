using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Domain.Shipments.Events;

internal sealed record ReturnShipmentCreatedDomainEvent(
    ShipmentId ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    TrackingNumber TrackingNumber,
    TimeProvider TimeProvider)
    : DomainEvent(TimeProvider);
