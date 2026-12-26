using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.PaymentIntents;

internal static class PaymentErrors
{
    public static readonly Error InvalidOrderGroupId =
        Error.Validation("Payments.InvalidOrderGroupId", "Order group identifier must be a non-empty GUID.");

    public static readonly Error InvalidBuyerId =
        Error.Validation("Payments.InvalidBuyerId", "Buyer identifier must be a non-empty GUID.");

    public static readonly Error InvalidStoreId =
        Error.Validation("Payments.InvalidStoreId", "Store identifier must be a non-empty GUID for ad wallet top-up payments.");

    public static readonly Error UnsupportedPaymentPurpose =
        Error.Validation("Payments.UnsupportedPaymentPurpose", "Payment purpose is not supported.");

    public static readonly Error InvalidIdempotencyKey =
        Error.Validation("Payments.InvalidIdempotencyKey", "Idempotency key is required and must be at most 128 characters.");

    public static readonly Error InvalidAmount =
        Error.Validation("Payments.InvalidAmount", "Payment amount must be greater than zero.");

    public static readonly Error CurrencyMismatch =
        Error.Validation("Payments.CurrencyMismatch", "Monetary amount currency must match the payment intent currency.");

    public static readonly Error InvalidProviderReference =
        Error.Validation("Payments.InvalidProviderReference", "Provider name and transaction identifier are required.");

    public static readonly Error FailureReasonRequired =
        Error.Validation("Payments.FailureReasonRequired", "A failure reason is required.");

    public static readonly Error VoidReasonRequired =
        Error.Validation("Payments.VoidReasonRequired", "A void reason is required.");

    public static readonly Error RefundReasonRequired =
        Error.Validation("Payments.RefundReasonRequired", "A refund reason is required.");

    public static readonly Error CaptureExceedsAuthorized =
        Error.Conflict("Payments.CaptureExceedsAuthorized", "Captured total cannot exceed the authorized amount.");

    public static readonly Error RefundExceedsCapture =
        Error.Conflict("Payments.RefundExceedsCapture", "Refund total cannot exceed the captured total on this payment intent.");

    public static readonly Error VoidAfterCapture =
        Error.Conflict("Payments.VoidAfterCapture", "Cannot void a payment intent after funds have been captured.");

    public static Error InvalidStatusTransition(PaymentStatus current, PaymentStatus target) =>
        Error.Conflict(
            "Payments.InvalidStatusTransition",
            $"Cannot transition payment intent from '{current}' to '{target}'.");
}
