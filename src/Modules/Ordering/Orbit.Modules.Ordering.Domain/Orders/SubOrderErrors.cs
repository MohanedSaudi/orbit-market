using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Orders;

internal static class SubOrderErrors
{
    public static readonly Error CannotCancelAfterShipment =
        Error.Conflict(
            "SubOrder.CannotCancelAfterShipment",
            "Cannot cancel a sub-order or line after shipment handover. Use the return flow instead.");

    public static readonly Error AlreadyCancelled =
        Error.Conflict("SubOrder.AlreadyCancelled", "Sub-order is already cancelled.");

    public static readonly Error EmptyLines =
        Error.Validation("SubOrder.EmptyLines", "A sub-order must contain at least one line.");

    public static readonly Error VendorMismatch =
        Error.Validation("SubOrder.VendorMismatch", "All lines in a sub-order must belong to the same vendor store.");

    public static readonly Error CurrencyMismatch =
        Error.Validation("SubOrder.CurrencyMismatch", "All monetary amounts in a sub-order must use the same currency.");

    public static readonly Error LineGrossMismatch =
        Error.Validation("SubOrder.LineGrossMismatch", "Line price snapshot gross amount must equal unit price times quantity.");

    public static readonly Error InvalidBuyerId =
        Error.Validation("SubOrder.InvalidBuyerId", "Buyer identifier must be a non-empty GUID.");

    public static readonly Error InvalidStoreId =
        Error.Validation("SubOrder.InvalidStoreId", "Store identifier must be a non-empty GUID.");

    public static readonly Error InvalidSkuId =
        Error.Validation("SubOrder.InvalidSkuId", "SKU identifier must be a non-empty GUID.");

    public static readonly Error InvalidSkuCode =
        Error.Validation("SubOrder.InvalidSkuCode", "SKU code is required.");

    public static readonly Error InvalidShipmentId =
        Error.Validation("SubOrder.InvalidShipmentId", "Shipment identifier must be a non-empty GUID.");

    public static readonly Error InvalidReturnWindow =
        Error.Validation("SubOrder.InvalidReturnWindow", "Return window must be at least 1 day.");

    public static readonly Error CancellationReasonRequired =
        Error.Validation("SubOrder.CancellationReasonRequired", "A cancellation reason is required.");

    public static readonly Error LineNotFound =
        Error.NotFound("SubOrder.LineNotFound", "The specified order line was not found.");

    public static readonly Error LineAlreadyCancelled =
        Error.Conflict("SubOrder.LineAlreadyCancelled", "The specified order line is already cancelled.");

    public static readonly Error ReturnWindowClosed =
        Error.Conflict("SubOrder.ReturnWindowClosed", "The 14-day return window for this sub-order has closed.");

    public static readonly Error ReturnWindowStillOpen =
        Error.Conflict("SubOrder.ReturnWindowStillOpen", "Cannot complete sub-order while the return window is still open.");

    public static readonly Error FlaggedForReview =
        Error.Conflict(
            "SubOrder.FlaggedForReview",
            "Sub-order is flagged for review and cannot be processed until the hold is cleared.");

    public static Error InvalidTransition(SubOrderStatus current, SubOrderStatus target) =>
        Error.Conflict(
            "SubOrder.InvalidTransition",
            $"Cannot transition sub-order from '{current}' to '{target}'.");

    public static Error InvalidAddress(string message) =>
        Error.Validation("SubOrder.InvalidAddress", message);

    public static Error InvalidPriceSnapshot(string message) =>
        Error.Validation("SubOrder.InvalidPriceSnapshot", message);
}
