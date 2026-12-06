using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Fulfillment.Infrastructure.Persistence;

namespace Orbit.Modules.Fulfillment.Infrastructure.Shipments;

internal sealed class ShipmentRepository(FulfillmentDbContext dbContext) : IShipmentRepository
{
    public Task<Shipment?> GetByIdAsync(ShipmentId id, CancellationToken cancellationToken) =>
        dbContext.Shipments
            .Include(s => s.TrackingEvents)
            .SingleOrDefaultAsync(s => s.Id == id, cancellationToken);

    public Task<Shipment?> GetBySubOrderIdAsync(
        Guid subOrderId,
        ShipmentDirection direction,
        CancellationToken cancellationToken) =>
        dbContext.Shipments
            .Include(s => s.TrackingEvents)
            .SingleOrDefaultAsync(s => s.SubOrderId == subOrderId && s.Direction == direction, cancellationToken);

    public Task<Shipment?> GetByTrackingNumberAsync(
        TrackingNumber trackingNumber,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(trackingNumber);

        return dbContext.Shipments
            .Include(s => s.TrackingEvents)
            .SingleOrDefaultAsync(
                s => s.TrackingNumber.CarrierCode == trackingNumber.CarrierCode
                    && s.TrackingNumber.Value == trackingNumber.Value,
                cancellationToken);
    }

    public Task AddAsync(Shipment shipment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(shipment);
        return dbContext.Shipments.AddAsync(shipment, cancellationToken).AsTask();
    }
}
