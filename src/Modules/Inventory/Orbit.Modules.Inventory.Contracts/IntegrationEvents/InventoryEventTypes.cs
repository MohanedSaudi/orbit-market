namespace Orbit.Modules.Inventory.Contracts.IntegrationEvents;

public static class InventoryEventTypes
{
    public const string StockAdjusted = "inventory.stock-adjusted";
    public const string StockReserved = "inventory.stock-reserved";
    public const string StockReservationFailed = "inventory.stock-reservation-failed";
    public const string ReservationCommitted = "inventory.reservation-committed";
    public const string ReservationReleased = "inventory.reservation-released";
    public const string ReservationExpired = "inventory.reservation-expired";
    public const string StockLow = "inventory.stock-low";
    public const string ItemRestocked = "inventory.item-restocked";
    public const string ItemMarkedDamaged = "inventory.item-marked-damaged";
}
