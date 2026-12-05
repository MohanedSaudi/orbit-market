using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Domain.Shipments.Events;

internal sealed record ShipmentDeliveredDomainEvent(
    ShipmentId ShipmentId,
    Guid SubOrderId,
    TrackingNumber TrackingNumber,
    DateTimeOffset DeliveredAt,
    TimeProvider TimeProvider)
    : DomainEvent(TimeProvider);
