using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Stores;

internal sealed record StoreId(Guid Value) : StronglyTypedId(Value)
{
    public static StoreId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static StoreId From(Guid value) => new(value);
}
