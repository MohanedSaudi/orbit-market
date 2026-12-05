using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Domain.Shipments;

internal static class ShipmentErrors
{
    public static readonly Error InvalidSubOrderId =
        Error.Validation("Fulfillment.InvalidSubOrderId", "Sub-order identifier must be a non-empty GUID.");

    public static readonly Error InvalidOrderGroupId =
        Error.Validation("Fulfillment.InvalidOrderGroupId", "Order group identifier must be a non-empty GUID.");

    public static readonly Error InvalidBuyerId =
        Error.Validation("Fulfillment.InvalidBuyerId", "Buyer identifier must be a non-empty GUID.");

    public static readonly Error InvalidStoreId =
        Error.Validation("Fulfillment.InvalidStoreId", "Store identifier must be a non-empty GUID.");

    public static readonly Error InvalidSourceEventId =
        Error.Validation("Fulfillment.InvalidSourceEventId", "Source event identifier must be a non-empty GUID.");

    public static readonly Error InvalidTrackingNumber =
        Error.Validation(
            "Fulfillment.InvalidTrackingNumber",
            "Carrier code (2-32 chars) and tracking number (4-64 alphanumeric/hyphen/underscore chars) are required.");

    public static readonly Error InvalidTrackingEventId =
        Error.Validation("Fulfillment.InvalidTrackingEventId", "External tracking event identifier is required.");

    public static readonly Error StatusDirectionMismatch =
        Error.Conflict("Fulfillment.StatusDirectionMismatch", "Reported status does not match the shipment direction.");

    public static readonly Error PendingShipmentAlreadyBooked =
        Error.Conflict("Fulfillment.PendingShipmentAlreadyBooked", "Pending shipment snapshot has already been booked.");

    public static Error InvalidShippingAddress(string detail) =>
        Error.Validation("Fulfillment.InvalidShippingAddress", detail);
}
