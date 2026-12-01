using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.PriceLists;

internal sealed record PriceListId : StronglyTypedId
{
    private PriceListId(Guid value)
        : base(value)
    {
    }

    public static PriceListId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static PriceListId From(Guid value) => new(value);
}

internal sealed record PriceEntryId : StronglyTypedId
{
    private PriceEntryId(Guid value)
        : base(value)
    {
    }

    public static PriceEntryId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static PriceEntryId From(Guid value) => new(value);
}

internal sealed record SkuId : StronglyTypedId
{
    private SkuId(Guid value)
        : base(value)
    {
    }

    public static SkuId From(Guid value) => new(value);
}

internal sealed record PriceSnapshotId : StronglyTypedId
{
    private PriceSnapshotId(Guid value)
        : base(value)
    {
    }

    public static PriceSnapshotId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));
}
