using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Checkout;

internal sealed record OrderGroupId : StronglyTypedId
{
    private OrderGroupId(Guid value)
        : base(value)
    {
    }

    public static OrderGroupId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static OrderGroupId From(Guid value) => new(value);
}
