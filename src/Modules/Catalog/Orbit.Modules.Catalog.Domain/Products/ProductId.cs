using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.Products;

internal sealed record ProductId(Guid Value) : StronglyTypedId(Value)
{
    public static ProductId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static ProductId From(Guid value) => new(value);
}
