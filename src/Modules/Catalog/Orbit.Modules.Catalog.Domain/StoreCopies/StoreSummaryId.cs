using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.StoreCopies;

internal sealed record StoreSummaryId(Guid Value) : StronglyTypedId(Value)
{
    public static StoreSummaryId From(Guid value) => new(value);
}
