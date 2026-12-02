namespace Orbit.Modules.Ordering.Domain.Orders;

internal enum SubOrderStatus
{
    Placed = 0,
    Confirmed = 1,
    Packed = 2,
    Shipped = 3,
    Delivered = 4,
    ReturnRequested = 5,
    Returned = 6,
    ReturnedToSender = 7,
    Refunded = 8,
    Completed = 9,
    Cancelled = 10,
}
