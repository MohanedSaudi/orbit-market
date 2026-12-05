using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Fulfillment.Infrastructure.Persistence;

namespace Orbit.Modules.Fulfillment.Infrastructure.Shipments;

internal sealed class PendingShipmentRepository(FulfillmentDbContext dbContext) : IPendingShipmentRepository
{
    public Task<PendingShipment?> GetBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken) =>
        dbContext.PendingShipments
            .SingleOrDefaultAsync(p => p.SubOrderId == subOrderId, cancellationToken);

    public Task AddAsync(PendingShipment pendingShipment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pendingShipment);
        return dbContext.PendingShipments.AddAsync(pendingShipment, cancellationToken).AsTask();
    }
}
