using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.Categories;

internal sealed record CategoryId(Guid Value) : StronglyTypedId(Value)
{
    public static CategoryId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static CategoryId From(Guid value) => new(value);
}
