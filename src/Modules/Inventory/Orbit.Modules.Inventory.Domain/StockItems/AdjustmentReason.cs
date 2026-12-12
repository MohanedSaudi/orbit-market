namespace Orbit.Modules.Inventory.Domain.StockItems;

internal enum AdjustmentReason
{
    InitialStock = 0,
    Restock = 1,
    ManualCorrection = 2,
    Damaged = 3,
    ReturnedGood = 4,
    ReturnWriteOff = 5,
    CycleCount = 6,
    FlashSaleAllocation = 7,
}
