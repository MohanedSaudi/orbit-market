using Orbit.Modules.Fulfillment.Contracts;
using Orbit.Modules.Fulfillment.Contracts.Dtos;
using Orbit.Modules.Fulfillment.Domain.Shipments;

namespace Orbit.Modules.Fulfillment.Application.PublicApi;

internal sealed class FulfillmentApi(
    IShipmentRepository shipmentRepository,
    IPendingShipmentRepository pendingShipmentRepository) : IFulfillmentApi
{
    public async Task<ShipmentDto?> GetShipmentBySubOrderIdAsync(
        Guid subOrderId,
        CancellationToken cancellationToken)
    {
        Shipment? shipment = await shipmentRepository
            .GetBySubOrderIdAsync(subOrderId, ShipmentDirection.Outbound, cancellationToken)
            .ConfigureAwait(false);

        return shipment is null ? null : MapShipmentDto(shipment);
    }

    public async Task<ShipmentDto?> GetReturnShipmentBySubOrderIdAsync(
        Guid subOrderId,
        CancellationToken cancellationToken)
    {
        Shipment? shipment = await shipmentRepository
            .GetBySubOrderIdAsync(subOrderId, ShipmentDirection.Return, cancellationToken)
            .ConfigureAwait(false);

        return shipment is null ? null : MapShipmentDto(shipment);
    }

    private static ShipmentDto MapShipmentDto(Shipment shipment) =>
        new(
            shipment.Id.Value,
            shipment.SubOrderId,
            shipment.StoreId,
            shipment.Direction.ToString(),
            shipment.Status.ToString(),
            shipment.TrackingNumber.CarrierCode,
            shipment.TrackingNumber.Value,
            shipment.CreatedAt,
            shipment.DeliveredAt,
            [.. shipment.TrackingEvents.Select(e => new ShipmentTrackingEventDto(
                e.ExternalEventId,
                e.ReportedStatus.ToString(),
                e.Location,
                e.Description,
                e.OccurredAt,
                e.RecordedAt))]);

    public async Task<PendingShipmentDto?> GetPendingShipmentBySubOrderIdAsync(
        Guid subOrderId,
        CancellationToken cancellationToken)
    {
        PendingShipment? pending = await pendingShipmentRepository
            .GetBySubOrderIdAsync(subOrderId, cancellationToken)
            .ConfigureAwait(false);

        if (pending is null)
        {
            return null;
        }

        ShippingAddress a = pending.ShippingAddress;
        return new PendingShipmentDto(
            pending.Id.Value,
            pending.SubOrderId,
            pending.OrderGroupId,
            pending.BuyerId,
            pending.StoreId,
            new ShippingAddressDto(
                a.RecipientName,
                a.Phone,
                a.Line1,
                a.Line2,
                a.City,
                a.GovernorateCode,
                a.PostalCode,
                a.CountryCode),
            pending.ConfirmedAt,
            pending.MaterializedAt,
            pending.BookedShipmentId?.Value);
    }
}
