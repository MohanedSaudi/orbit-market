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

    public static readonly Error EmailNotVerified =
        Error.Forbidden("Checkout.EmailNotVerified", "Email address must be verified before checkout.");

    public static readonly Error CartNotFound =
        Error.NotFound("Checkout.CartNotFound", "No active cart was found for the current buyer.");

    public static readonly Error CartEmpty =
        Error.Validation("Checkout.CartEmpty", "Cannot start checkout with an empty cart.");

    public static readonly Error OrderGroupNotFound =
        Error.NotFound("Checkout.OrderGroupNotFound", "The requested checkout order group was not found.");

    public static readonly Error InvalidPricingSnapshot =
        Error.Validation("Checkout.InvalidPricingSnapshot", "Checkout pricing snapshot must contain at least one line matching the checkout currency.");

    public static readonly Error MissingPricingSnapshot =
        Error.Conflict("Checkout.MissingPricingSnapshot", "Checkout pricing snapshot is missing for this order group.");

    public static readonly Error PaymentIntentMismatch =
        Error.Conflict("Checkout.PaymentIntentMismatch", "Payment intent identifier does not match the checkout order group.");

    public static Error PricingFailed(string? code, string? description, string? errorType = null)
    {
        string resolvedCode = string.IsNullOrWhiteSpace(code) ? "Checkout.PricingFailed" : code;
        string resolvedDescription = string.IsNullOrWhiteSpace(description) ? "Cart pricing failed." : description;

        if (string.Equals(errorType, nameof(ErrorType.Validation), StringComparison.OrdinalIgnoreCase))
        {
            return Error.Validation(resolvedCode, resolvedDescription);
        }

        if (string.Equals(errorType, nameof(ErrorType.NotFound), StringComparison.OrdinalIgnoreCase))
        {
            return Error.NotFound(resolvedCode, resolvedDescription);
        }

        if (string.Equals(errorType, nameof(ErrorType.Forbidden), StringComparison.OrdinalIgnoreCase))
        {
            return Error.Forbidden(resolvedCode, resolvedDescription);
        }

        if (string.Equals(errorType, nameof(ErrorType.Failure), StringComparison.OrdinalIgnoreCase))
        {
            return Error.Failure(resolvedCode, resolvedDescription);
        }

        return Error.Conflict(resolvedCode, resolvedDescription);
    }

    public static Error StockReservationFailed(string? code, string? description) =>
        Error.Conflict(
            string.IsNullOrWhiteSpace(code) ? "Checkout.StockReservationFailed" : code,
            string.IsNullOrWhiteSpace(description) ? "Unable to reserve stock for one or more cart items." : description);

    public static Error PaymentInitiationFailed(string? code, string? description) =>
        Error.Failure(
            string.IsNullOrWhiteSpace(code) ? "Checkout.PaymentInitiationFailed" : code,
            string.IsNullOrWhiteSpace(description) ? "Unable to initiate payment for checkout." : description);

    public static Error GatewayUnavailable(string gatewayName) =>
        Error.Failure("Checkout.GatewayUnavailable", $"Upstream '{gatewayName}' service is temporarily unavailable.");

    public static Error StepAlreadyExecuted(CheckoutStep step) =>
        Error.Conflict("Checkout.StepAlreadyExecuted", $"Checkout saga step '{step}' has already been executed.");

    public static Error InvalidStepTransition(CheckoutStep current, CheckoutStep target) =>
        Error.Conflict("Checkout.InvalidStepTransition", $"Cannot advance checkout saga from '{current}' to '{target}'.");

    public static Error VendorSuspended(Guid storeId) =>
        Error.Conflict("Checkout.VendorSuspended", $"Store '{storeId:D}' is currently suspended and cannot accept new orders.");
}
