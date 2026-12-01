using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.Products;

internal sealed record ProductMediaId(Guid Value) : StronglyTypedId(Value)
{
    public static ProductMediaId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static ProductMediaId From(Guid value) => new(value);
}
