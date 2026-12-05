namespace Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;

public static class FulfillmentEventTypes
{
    public const string ShipmentCreated = "fulfillment.shipment-created";
    public const string ShipmentInTransit = "fulfillment.shipment-in-transit";
    public const string ShipmentDelivered = "fulfillment.shipment-delivered";
    public const string DeliveryFailed = "fulfillment.delivery-failed";
    public const string ReturnShipmentCreated = "fulfillment.return-shipment-created";
    public const string ReturnReceived = "fulfillment.return-received";
}
