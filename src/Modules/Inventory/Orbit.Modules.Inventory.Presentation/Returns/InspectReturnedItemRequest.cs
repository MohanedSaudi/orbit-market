namespace Orbit.Modules.Inventory.Presentation.Returns;

internal sealed record InspectReturnedItemRequest(
    Guid StockItemId,
    int Quantity,
    string Condition,
    string? Notes = null);
