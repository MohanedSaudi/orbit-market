namespace Orbit.Modules.Inventory.Contracts.Dtos;

public sealed record FlashSaleBucketDto(
    Guid BucketId,
    int BucketIndex,
    int Allocated,
    int Reserved,
    int Committed,
    int Available);

public sealed record FlashSaleRuleDto(
    Guid FlashSaleRuleId,
    Guid StoreId,
    Guid StockItemId,
    Guid SkuId,
    int MaxPerBuyer,
    int TotalAllocated,
    int BucketCount,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsActive,
    IReadOnlyList<FlashSaleBucketDto> Buckets);
