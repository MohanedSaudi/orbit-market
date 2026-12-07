using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Infrastructure.Persistence;

namespace Orbit.Modules.Ordering.Infrastructure.Checkout;

internal sealed class OrderGroupRepository(OrderingDbContext dbContext) : IOrderGroupRepository
{
    public Task<OrderGroup?> GetByIdAsync(OrderGroupId orderGroupId, CancellationToken cancellationToken) =>
        dbContext.OrderGroups
            .FirstOrDefaultAsync(x => x.Id == orderGroupId, cancellationToken);

    public Task<OrderGroup?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken) =>
        dbContext.OrderGroups
            .FirstOrDefaultAsync(x => x.IdempotencyKey == idempotencyKey, cancellationToken);

    public async Task<IReadOnlyList<OrderGroup>> GetByBuyerIdAsync(
        Guid buyerId,
        CancellationToken cancellationToken) =>
        await dbContext.OrderGroups
            .Where(x => x.BuyerId == buyerId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task AddAsync(OrderGroup orderGroup, CancellationToken cancellationToken) =>
        await dbContext.OrderGroups.AddAsync(orderGroup, cancellationToken).ConfigureAwait(false);
}
