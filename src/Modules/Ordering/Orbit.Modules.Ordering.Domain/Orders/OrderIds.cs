using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Orders;

internal sealed record SubOrderId : StronglyTypedId
{
    private SubOrderId(Guid value)
        : base(value)
    {
    }

    public static SubOrderId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static SubOrderId From(Guid value) => new(value);
}

internal sealed record OrderLineId : StronglyTypedId
{
    private OrderLineId(Guid value)
        : base(value)
    {
    }

    public static OrderLineId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static OrderLineId From(Guid value) => new(value);
}

internal sealed record PriceSnapshotId : StronglyTypedId
{
    private PriceSnapshotId(Guid value)
        : base(value)
    {
    }

    public static PriceSnapshotId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static PriceSnapshotId From(Guid value) => new(value);
}
