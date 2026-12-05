namespace Orbit.Modules.Fulfillment.Domain.Shipments;

internal enum ShipmentDirection
{
    Outbound = 1,
    Return = 2,
}

internal enum ShipmentStatus
{
    Created = 1,
    InTransit = 2,
    OutForDelivery = 3,
    Delivered = 4,
    DeliveryFailed = 5,
    ReturnCreated = 10,
    ReturnInTransit = 11,
    ReturnReceived = 12,
}

internal enum TrackingUpdateOutcome
{
    Applied = 1,
    Duplicate = 2,
    IgnoredOutOfOrder = 3,
}
