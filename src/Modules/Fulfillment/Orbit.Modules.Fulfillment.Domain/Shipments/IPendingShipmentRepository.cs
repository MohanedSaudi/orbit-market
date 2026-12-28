namespace Orbit.Modules.Fulfillment.Domain.Shipments;

internal interface IPendingShipmentRepository
{
    Task<PendingShipment?> GetBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PendingShipment>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken);

    Task AddAsync(PendingShipment pendingShipment, CancellationToken cancellationToken);
}
