namespace Orbit.Modules.Ordering.Contracts.IntegrationEvents;

public static class OrderingEventTypes
{
    public const string CheckoutStarted = "ordering.checkout-started";
    public const string OrderGroupPlaced = "ordering.order-group-placed";
    public const string OrderGroupRejected = "ordering.order-group-rejected";
    public const string OrderPlaced = "ordering.order-placed";
    public const string OrderConfirmed = "ordering.order-confirmed";
    public const string OrderPacked = "ordering.order-packed";
    public const string OrderShipped = "ordering.order-shipped";
    public const string OrderDelivered = "ordering.order-delivered";
    public const string OrderCancelled = "ordering.order-cancelled";
    public const string LineCancelled = "ordering.line-cancelled";
    public const string ReturnRequested = "ordering.return-requested";
    public const string ReturnApproved = "ordering.return-approved";
    public const string ReturnRejected = "ordering.return-rejected";
    public const string ReturnCompleted = "ordering.return-completed";
    public const string ReturnWindowClosed = "ordering.return-window-closed";
    public const string OrderCompleted = "ordering.order-completed";
}
