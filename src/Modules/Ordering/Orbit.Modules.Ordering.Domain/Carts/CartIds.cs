using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Carts;

internal sealed record CartId : StronglyTypedId
{
    private CartId(Guid value)
        : base(value)
    {
    }

    public static CartId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static CartId From(Guid value) => new(value);
}

internal sealed record CartItemId : StronglyTypedId
{
    private CartItemId(Guid value)
        : base(value)
    {
    }

    public static CartItemId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static CartItemId From(Guid value) => new(value);
}
