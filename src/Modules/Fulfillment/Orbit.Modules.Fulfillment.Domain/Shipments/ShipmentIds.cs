using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Domain.Shipments;

internal sealed record ShipmentId : StronglyTypedId
{
    public ShipmentId(Guid value)
        : base(value)
    {
    }

    public static ShipmentId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));
}

internal sealed record PendingShipmentId : StronglyTypedId
{
    public PendingShipmentId(Guid value)
        : base(value)
    {
    }

    public static PendingShipmentId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));
}
