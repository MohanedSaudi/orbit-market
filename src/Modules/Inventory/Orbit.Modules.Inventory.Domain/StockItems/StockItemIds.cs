using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.StockItems;

internal sealed record StockItemId : StronglyTypedId
{
    private StockItemId(Guid value)
        : base(value)
    {
    }

    public static StockItemId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static StockItemId From(Guid value) => new(value);
}

internal sealed record SkuId : StronglyTypedId
{
    private SkuId(Guid value)
        : base(value)
    {
    }

    public static SkuId From(Guid value) => new(value);
}

internal sealed record WarehouseId : StronglyTypedId
{
    private WarehouseId(Guid value)
        : base(value)
    {
    }

    public static WarehouseId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static WarehouseId From(Guid value) => new(value);
}

internal sealed record StockAdjustmentId : StronglyTypedId
{
    private StockAdjustmentId(Guid value)
        : base(value)
    {
    }

    public static StockAdjustmentId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static StockAdjustmentId From(Guid value) => new(value);
}
