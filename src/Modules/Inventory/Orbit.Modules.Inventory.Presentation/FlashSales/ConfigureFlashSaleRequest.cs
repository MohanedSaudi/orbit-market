namespace Orbit.Modules.Inventory.Presentation.FlashSales;

internal sealed record ConfigureFlashSaleRequest(
    Guid StockItemId,
    int MaxPerBuyer,
    int TotalAllocated,
    int? BucketCount,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt);
