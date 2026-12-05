namespace Orbit.Modules.Fulfillment.Domain.Shipments;

internal interface IShipmentRepository
{
    Task<Shipment?> GetByIdAsync(ShipmentId id, CancellationToken cancellationToken);

    Task<Shipment?> GetBySubOrderIdAsync(
        Guid subOrderId,
        ShipmentDirection direction,
        CancellationToken cancellationToken);

    Task AddAsync(Shipment shipment, CancellationToken cancellationToken);
}
