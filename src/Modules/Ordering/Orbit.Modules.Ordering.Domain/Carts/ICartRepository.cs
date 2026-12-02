namespace Orbit.Modules.Ordering.Domain.Carts;

internal interface ICartRepository
{
    Task<Cart?> GetByIdAsync(CartId cartId, CancellationToken cancellationToken);

    Task<Cart?> GetActiveByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken);

    Task<Cart?> GetActiveByGuestTokenAsync(string guestToken, CancellationToken cancellationToken);

    Task AddAsync(Cart cart, CancellationToken cancellationToken);
}
