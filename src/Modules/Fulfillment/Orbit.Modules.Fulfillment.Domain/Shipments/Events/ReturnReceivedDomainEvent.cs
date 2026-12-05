using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Domain.Shipments.Events;

internal sealed record ReturnReceivedDomainEvent(
    ShipmentId ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    DateTimeOffset ReceivedAt,
    TimeProvider TimeProvider)
    : DomainEvent(TimeProvider);
