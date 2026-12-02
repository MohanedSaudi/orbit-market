using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Infrastructure.Persistence;

namespace Orbit.Modules.Ordering.Infrastructure.Carts;

internal sealed class CartRepository(OrderingDbContext dbContext) : ICartRepository
{
    public Task<Cart?> GetByIdAsync(CartId cartId, CancellationToken cancellationToken) =>
        dbContext.Carts
            .Include("_items")
            .FirstOrDefaultAsync(x => x.Id == cartId, cancellationToken);

    public Task<Cart?> GetActiveByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken) =>
        dbContext.Carts
            .Include("_items")
            .FirstOrDefaultAsync(x => x.BuyerId == buyerId && x.Status == CartStatus.Active, cancellationToken);

    public Task<Cart?> GetActiveByGuestTokenAsync(string guestToken, CancellationToken cancellationToken) =>
        dbContext.Carts
            .Include("_items")
            .FirstOrDefaultAsync(x => x.GuestToken == guestToken && x.Status == CartStatus.Active, cancellationToken);

    public async Task AddAsync(Cart cart, CancellationToken cancellationToken) =>
        await dbContext.Carts.AddAsync(cart, cancellationToken).ConfigureAwait(false);
}
