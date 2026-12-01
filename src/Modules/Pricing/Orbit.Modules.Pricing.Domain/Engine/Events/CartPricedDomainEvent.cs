using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Domain.Engine.Events;

internal sealed record CartPricedDomainEvent : DomainEvent
{
    public CartPricedDomainEvent(
        PriceSnapshotId snapshotId,
        int lineCount,
        Money grandTotal,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        SnapshotId = snapshotId;
        LineCount = lineCount;
        GrandTotal = grandTotal;
    }

    public PriceSnapshotId SnapshotId { get; }

    public int LineCount { get; }

    public Money GrandTotal { get; }
}
