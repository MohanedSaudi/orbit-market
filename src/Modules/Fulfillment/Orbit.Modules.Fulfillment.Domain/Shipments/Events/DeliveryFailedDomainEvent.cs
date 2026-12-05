using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Domain.Shipments.Events;

internal sealed record DeliveryFailedDomainEvent(
    ShipmentId ShipmentId,
    Guid SubOrderId,
    TrackingNumber TrackingNumber,
    string Reason,
    TimeProvider TimeProvider)
    : DomainEvent(TimeProvider);
