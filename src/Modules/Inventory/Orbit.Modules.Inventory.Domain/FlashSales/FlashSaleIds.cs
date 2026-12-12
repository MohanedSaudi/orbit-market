using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.FlashSales;

internal sealed record FlashSaleRuleId : StronglyTypedId
{
    private FlashSaleRuleId(Guid value)
        : base(value)
    {
    }

    public static FlashSaleRuleId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static FlashSaleRuleId From(Guid value) => new(value);
}

internal sealed record FlashSaleBucketId : StronglyTypedId
{
    private FlashSaleBucketId(Guid value)
        : base(value)
    {
    }

    public static FlashSaleBucketId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static FlashSaleBucketId From(Guid value) => new(value);
}
