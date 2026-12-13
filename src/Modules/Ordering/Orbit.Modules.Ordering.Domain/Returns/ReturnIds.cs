using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Returns;

internal sealed record ReturnRequestId : StronglyTypedId
{
    private ReturnRequestId(Guid value)
        : base(value)
    {
    }

    public static ReturnRequestId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static ReturnRequestId From(Guid value) => new(value);
}
