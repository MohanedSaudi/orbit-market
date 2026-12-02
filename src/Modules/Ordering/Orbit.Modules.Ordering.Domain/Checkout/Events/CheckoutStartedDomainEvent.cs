using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Carts;

namespace Orbit.Modules.Ordering.Domain.Checkout.Events;

internal sealed record CheckoutStartedDomainEvent : DomainEvent
{
    public CheckoutStartedDomainEvent(
        OrderGroupId orderGroupId,
        Guid buyerId,
        CartId cartId,
        DateTimeOffset expiresAt,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        CartId = cartId;
        ExpiresAt = expiresAt;
    }

    public OrderGroupId OrderGroupId { get; }

    public Guid BuyerId { get; }

    public CartId CartId { get; }

    public DateTimeOffset ExpiresAt { get; }
}
