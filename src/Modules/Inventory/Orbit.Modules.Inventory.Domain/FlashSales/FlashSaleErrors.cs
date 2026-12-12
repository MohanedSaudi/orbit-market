using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.FlashSales;

internal static class FlashSaleErrors
{
    public static readonly Error InvalidStoreId = Error.Validation(
        "Inventory.FlashSale.InvalidStoreId",
        "Store identifier cannot be empty.");

    public static readonly Error InvalidPurchaseLimit = Error.Validation(
        "Inventory.FlashSale.InvalidPurchaseLimit",
        "Per-buyer purchase limit must be between 1 and 1000 units.");

    public static readonly Error InvalidBucketCount = Error.Validation(
        "Inventory.FlashSale.InvalidBucketCount",
        "Bucket count must be between 1 and 64.");

    public static readonly Error InvalidAllocation = Error.Validation(
        "Inventory.FlashSale.InvalidAllocation",
        "Total flash-sale allocation must be at least 1, at least the bucket count, and at least the per-buyer limit.");

    public static readonly Error InvalidWindow = Error.Validation(
        "Inventory.FlashSale.InvalidWindow",
        "Flash sale end time must be strictly after start time.");

    public static readonly Error InsufficientStockForAllocation = Error.Conflict(
        "Inventory.FlashSale.InsufficientStockForAllocation",
        "Available stock is insufficient to allocate the requested flash-sale quantity.");

    public static readonly Error OverlappingActiveFlashSale = Error.Conflict(
        "Inventory.FlashSale.OverlappingActiveFlashSale",
        "An active flash sale already overlaps the requested window for this SKU.");

    public static readonly Error FlashSaleNotFound = Error.NotFound(
        "Inventory.FlashSale.NotFound",
        "No active flash sale was found for the specified SKU.");

    public static readonly Error PurchaseLimitExceeded = Error.Conflict(
        "Inventory.FlashSale.PurchaseLimitExceeded",
        "Requested quantity exceeds the per-buyer purchase limit for this flash sale.");
}
