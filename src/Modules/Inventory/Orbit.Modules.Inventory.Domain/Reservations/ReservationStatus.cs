namespace Orbit.Modules.Inventory.Domain.Reservations;

internal enum ReservationStatus
{
    Active = 0,
    Committed = 1,
    Released = 2,
    Expired = 3,
}
