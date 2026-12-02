using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Carts;

internal sealed class CartItem : Entity<CartItemId>
{
    private CartItem(
        CartItemId id,
        CartId cartId,
        Guid skuId,
        Guid storeId,
        Quantity quantity,
        DateTimeOffset now)
        : base(id)
    {
        CartId = cartId;
        SkuId = skuId;
        StoreId = storeId;
        Quantity = quantity;
        AddedAt = now;
        UpdatedAt = now;
    }

    private CartItem()
    {
        CartId = null!;
        Quantity = Quantity.Zero;
    }

    public CartId CartId { get; private set; }

    public Guid SkuId { get; private set; }

    public Guid StoreId { get; private set; }

    public Quantity Quantity { get; private set; }

    public DateTimeOffset AddedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    internal static CartItem Create(
        CartId cartId,
        Guid skuId,
        Guid storeId,
        Quantity quantity,
        TimeProvider timeProvider) =>
        new(CartItemId.New(timeProvider), cartId, skuId, storeId, quantity, timeProvider.GetUtcNow());

    internal void UpdateQuantity(Quantity quantity, DateTimeOffset now)
    {
        Quantity = quantity;
        UpdatedAt = now;
    }
}
