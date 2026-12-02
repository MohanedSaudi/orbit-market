using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Checkout.Events;

internal sealed record OrderGroupRejectedDomainEvent : DomainEvent
{
    public OrderGroupRejectedDomainEvent(
        OrderGroupId orderGroupId,
        Guid buyerId,
        bool isExpired,
        string reason,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        IsExpired = isExpired;
        Reason = reason;
    }

    public OrderGroupId OrderGroupId { get; }

    public Guid BuyerId { get; }

    public bool IsExpired { get; }

    public string Reason { get; }
}
