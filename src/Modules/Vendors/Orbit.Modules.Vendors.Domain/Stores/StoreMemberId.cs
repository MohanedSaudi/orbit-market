using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Stores;

internal sealed record StoreMemberId(Guid Value) : StronglyTypedId(Value)
{
    public static StoreMemberId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static StoreMemberId From(Guid value) => new(value);
}
