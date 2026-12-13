using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.Returns;

internal sealed record InspectionResultId : StronglyTypedId
{
    private InspectionResultId(Guid value)
        : base(value)
    {
    }

    public static InspectionResultId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static InspectionResultId From(Guid value) => new(value);
}

internal sealed record DamagedStockEntryId : StronglyTypedId
{
    private DamagedStockEntryId(Guid value)
        : base(value)
    {
    }

    public static DamagedStockEntryId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static DamagedStockEntryId From(Guid value) => new(value);
}
