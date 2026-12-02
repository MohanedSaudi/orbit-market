namespace Orbit.Modules.Ordering.Domain.Checkout;

internal enum CheckoutStep
{
    Started = 0,
    Priced = 1,
    StockReserved = 2,
    PaymentInitiated = 3,
    Completed = 4,
    Compensating = 5,
    Rejected = 6,
    Expired = 7,
}
