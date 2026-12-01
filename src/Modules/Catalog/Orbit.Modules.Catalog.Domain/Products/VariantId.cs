using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.Products;

internal sealed record VariantId(Guid Value) : StronglyTypedId(Value)
{
    public static VariantId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static VariantId From(Guid value) => new(value);
}
