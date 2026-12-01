namespace Orbit.Modules.Inventory.Presentation.StockItems;

public sealed record AdjustStockRequest(
    int Delta,
    string Reason,
    string? Reference);
