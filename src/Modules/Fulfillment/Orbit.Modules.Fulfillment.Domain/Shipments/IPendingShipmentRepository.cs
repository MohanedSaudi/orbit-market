namespace Orbit.Modules.Fulfillment.Domain.Shipments;

internal interface IPendingShipmentRepository
{
    Task<PendingShipment?> GetBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken);

    Task AddAsync(PendingShipment pendingShipment, CancellationToken cancellationToken);
}
