using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Domain.Returns.Events;

internal sealed record ReturnCompletedDomainEvent : DomainEvent
{
    public ReturnCompletedDomainEvent(
        ReturnRequestId returnRequestId,
        SubOrderId subOrderId,
        OrderGroupId orderGroupId,
        Guid buyerId,
        Guid storeId,
        ReturnReason reason,
        Money refundAmount,
        string? resolutionNote,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        ReturnRequestId = returnRequestId;
        SubOrderId = subOrderId;
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        StoreId = storeId;
        Reason = reason;
        RefundAmount = refundAmount;
        ResolutionNote = resolutionNote;
    }

    public ReturnRequestId ReturnRequestId { get; }

    public SubOrderId SubOrderId { get; }

    public OrderGroupId OrderGroupId { get; }

    public Guid BuyerId { get; }

    public Guid StoreId { get; }

    public ReturnReason Reason { get; }

    public Money RefundAmount { get; }

    public string? ResolutionNote { get; }
}
