using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Applications;

internal sealed record VendorApplicationId(Guid Value) : StronglyTypedId(Value)
{
    public static VendorApplicationId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static VendorApplicationId From(Guid value) => new(value);
}
