using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Fulfillment.Infrastructure.Persistence;

namespace Orbit.Modules.Fulfillment.Infrastructure.Shipments;

internal sealed class PendingShipmentRepository(FulfillmentDbContext dbContext) : IPendingShipmentRepository
{
    public Task<PendingShipment?> GetBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken) =>
        dbContext.PendingShipments
            .SingleOrDefaultAsync(p => p.SubOrderId == subOrderId, cancellationToken);

    public async Task<IReadOnlyList<PendingShipment>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken) =>
        await dbContext.PendingShipments
            .Where(p => p.BuyerId == buyerId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task AddAsync(PendingShipment pendingShipment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pendingShipment);
        return dbContext.PendingShipments.AddAsync(pendingShipment, cancellationToken).AsTask();
    }
}
