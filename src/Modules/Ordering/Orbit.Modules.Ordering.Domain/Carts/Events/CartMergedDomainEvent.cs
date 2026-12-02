using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Carts.Events;

internal sealed record CartMergedDomainEvent : DomainEvent
{
    public CartMergedDomainEvent(
        CartId targetCartId,
        CartId sourceGuestCartId,
        Guid buyerId,
        int mergedItemCount,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        TargetCartId = targetCartId;
        SourceGuestCartId = sourceGuestCartId;
        BuyerId = buyerId;
        MergedItemCount = mergedItemCount;
    }

    public CartId TargetCartId { get; }

    public CartId SourceGuestCartId { get; }

    public Guid BuyerId { get; }

    public int MergedItemCount { get; }
}
