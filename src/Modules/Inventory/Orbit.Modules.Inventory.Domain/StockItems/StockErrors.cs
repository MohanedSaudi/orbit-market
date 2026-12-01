using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.StockItems;

internal static class StockErrors
{
    public static readonly Error InsufficientStock = Error.Conflict(
        "Inventory.Stock.InsufficientStock",
        "Available stock is insufficient to fulfill the requested quantity.");

    public static readonly Error InsufficientReservedStock = Error.Conflict(
        "Inventory.Stock.InsufficientReservedStock",
        "Reserved stock is lower than the requested quantity.");

    public static readonly Error AdjustmentWouldMakeAvailableNegative = Error.Conflict(
        "Inventory.Stock.AvailableNegative",
        "Adjustment would reduce on-hand stock below currently reserved stock.");

    public static readonly Error InvalidQuantity = Error.Validation(
        "Inventory.Stock.InvalidQuantity",
        "Quantity must be a positive integer within supported range.");

    public static readonly Error ZeroAdjustment = Error.Validation(
        "Inventory.Stock.ZeroAdjustment",
        "Stock adjustment delta cannot be zero.");

    public static readonly Error InvalidThreshold = Error.Validation(
        "Inventory.Stock.InvalidThreshold",
        "Low stock threshold cannot be negative.");

    public static readonly Error InvalidStoreId = Error.Validation(
        "Inventory.Stock.InvalidStoreId",
        "Store identifier cannot be empty.");

    public static readonly Error InvalidSkuCode = Error.Validation(
        "Inventory.Stock.InvalidSkuCode",
        "SKU code is required and must not exceed 64 characters.");

    public static readonly Error StockItemInactive = Error.Conflict(
        "Inventory.Stock.Inactive",
        "Stock item is inactive and cannot be reserved.");

    public static readonly Error StockItemNotFound = Error.NotFound(
        "Inventory.Stock.NotFound",
        "Stock item was not found.");

    public static readonly Error InvalidWarehouse = Error.Validation(
        "Inventory.Warehouse.Invalid",
        "Warehouse code and name are required and must be within length limits.");
}
