using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Domain.Returns.Events;

internal sealed record ReturnRejectedDomainEvent : DomainEvent
{
    public ReturnRejectedDomainEvent(
        ReturnRequestId returnRequestId,
        SubOrderId subOrderId,
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid storeId,
        Guid rejectedByUserId,
        string rejectionReason,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        ReturnRequestId = returnRequestId;
        SubOrderId = subOrderId;
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        StoreId = storeId;
        RejectedByUserId = rejectedByUserId;
        RejectionReason = rejectionReason;
    }

    public ReturnRequestId ReturnRequestId { get; }

    public SubOrderId SubOrderId { get; }

    public OrderGroupId OrderGroupId { get; }

    public Guid BuyerId { get; }

    public Guid StoreId { get; }

    public Guid RejectedByUserId { get; }

    public string RejectionReason { get; }
}
