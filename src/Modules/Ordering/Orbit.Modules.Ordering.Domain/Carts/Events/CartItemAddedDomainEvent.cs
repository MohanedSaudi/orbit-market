using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Carts.Events;

internal sealed record CartItemAddedDomainEvent : DomainEvent
{
    public CartItemAddedDomainEvent(
        CartId cartId,
        Guid skuId,
        Guid storeId,
        int quantity,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        CartId = cartId;
        SkuId = skuId;
        StoreId = storeId;
        Quantity = quantity;
    }

    public CartId CartId { get; }

    public Guid SkuId { get; }

    public Guid StoreId { get; }

    public int Quantity { get; }
}
