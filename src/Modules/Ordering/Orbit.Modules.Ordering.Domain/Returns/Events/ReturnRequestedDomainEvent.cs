using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Domain.Returns.Events;

internal sealed record ReturnRequestedDomainEvent : DomainEvent
{
    public ReturnRequestedDomainEvent(
        ReturnRequestId returnRequestId,
        SubOrderId subOrderId,
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid storeId,
        ReturnReason reason,
        string? details,
        IReadOnlyList<string> photoUrls,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        ReturnRequestId = returnRequestId;
        SubOrderId = subOrderId;
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        StoreId = storeId;
        Reason = reason;
        Details = details;
        PhotoUrls = photoUrls;
    }

    public ReturnRequestId ReturnRequestId { get; }

    public SubOrderId SubOrderId { get; }

    public OrderGroupId OrderGroupId { get; }

    public Guid BuyerId { get; }

    public Guid StoreId { get; }

    public ReturnReason Reason { get; }

    public string? Details { get; }

    public IReadOnlyList<string> PhotoUrls { get; }
}
