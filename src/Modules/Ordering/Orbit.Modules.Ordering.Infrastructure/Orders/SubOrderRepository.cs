using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Infrastructure.Persistence;

namespace Orbit.Modules.Ordering.Infrastructure.Orders;

internal sealed class SubOrderRepository(OrderingDbContext dbContext) : ISubOrderRepository
{
    public Task<SubOrder?> GetByIdAsync(SubOrderId subOrderId, CancellationToken cancellationToken) =>
        dbContext.SubOrders
            .Include("_lines")
            .FirstOrDefaultAsync(x => x.Id == subOrderId, cancellationToken);

    public async Task<IReadOnlyList<SubOrder>> GetByOrderGroupIdAsync(
        OrderGroupId orderGroupId,
        CancellationToken cancellationToken) =>
        await dbContext.SubOrders
            .Include("_lines")
            .Where(x => x.OrderGroupId == orderGroupId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<SubOrder>> GetByBuyerIdAsync(
        Guid buyerId,
        CancellationToken cancellationToken) =>
        await dbContext.SubOrders
            .Include("_lines")
            .Where(x => x.BuyerId == buyerId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<SubOrder>> GetUnshippedByStoreIdAsync(
        Guid storeId,
        CancellationToken cancellationToken) =>
        await dbContext.SubOrders
            .Where(x => x.StoreId == storeId
                        && (x.Status == SubOrderStatus.Placed
                            || x.Status == SubOrderStatus.Confirmed
                            || x.Status == SubOrderStatus.Packed))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task AddRangeAsync(IEnumerable<SubOrder> subOrders, CancellationToken cancellationToken) =>
        await dbContext.SubOrders.AddRangeAsync(subOrders, cancellationToken).ConfigureAwait(false);
}
