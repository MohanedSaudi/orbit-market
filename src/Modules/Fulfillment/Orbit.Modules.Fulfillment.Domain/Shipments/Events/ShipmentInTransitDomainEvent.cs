using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Domain.Shipments.Events;

internal sealed record ShipmentInTransitDomainEvent(
    ShipmentId ShipmentId,
    Guid SubOrderId,
    TrackingNumber TrackingNumber,
    string? Location,
    TimeProvider TimeProvider)
    : DomainEvent(TimeProvider);
