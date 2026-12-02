using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Checkout;

internal static class CheckoutErrors
{
    public static readonly Error InvalidBuyerId =
        Error.Validation("Checkout.InvalidBuyerId", "Buyer identifier must be a non-empty GUID.");

    public static readonly Error IdempotencyKeyRequired =
        Error.Validation("Checkout.IdempotencyKeyRequired", "An idempotency key is required to start checkout.");

    public static readonly Error InvalidReservationTtl =
        Error.Validation("Checkout.InvalidReservationTtl", "Reservation TTL must be greater than zero.");

    public static readonly Error CurrencyMismatch =
        Error.Validation("Checkout.CurrencyMismatch", "Price snapshot currency must match the checkout currency.");

    public static readonly Error EmptyReservations =
        Error.Validation("Checkout.EmptyReservations", "At least one stock reservation identifier is required.");

    public static readonly Error InvalidPaymentIntentId =
        Error.Validation("Checkout.InvalidPaymentIntentId", "Payment intent identifier must be a non-empty GUID.");

    public static readonly Error EmptySubOrders =
        Error.Validation("Checkout.EmptySubOrders", "At least one sub-order must be created to complete checkout.");

    public static readonly Error ReasonRequired =
        Error.Validation("Checkout.ReasonRequired", "A failure or rejection reason is required.");

    public static readonly Error Expired =
        Error.Conflict("Checkout.Expired", "Checkout reservation window has expired.");

    public static readonly Error CannotCompensateCompleted =
        Error.Conflict("Checkout.CannotCompensateCompleted", "Cannot compensate a checkout that has already completed.");

    public static readonly Error CompensationNotStarted =
        Error.Conflict("Checkout.CompensationNotStarted", "Compensation must be started before recording compensation steps.");

    public static readonly Error CompensationIncomplete =
        Error.Conflict("Checkout.CompensationIncomplete", "All required compensation steps must finish before finalizing.");

    public static Error StepAlreadyExecuted(CheckoutStep step) =>
        Error.Conflict("Checkout.StepAlreadyExecuted", $"Checkout saga step '{step}' has already been executed.");

    public static Error InvalidStepTransition(CheckoutStep current, CheckoutStep target) =>
        Error.Conflict("Checkout.InvalidStepTransition", $"Cannot advance checkout saga from '{current}' to '{target}'.");
}
