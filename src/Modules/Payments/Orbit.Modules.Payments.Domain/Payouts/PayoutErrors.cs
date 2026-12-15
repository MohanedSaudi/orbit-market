using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Payouts;

internal static class PayoutErrors
{
    public static readonly Error InvalidVendorId =
        Error.Validation("Payments.Payouts.InvalidVendorId", "Vendor identifier must be a non-empty GUID.");

    public static readonly Error InvalidChangedByUserId =
        Error.Validation("Payments.Payouts.InvalidChangedByUserId", "Acting user identifier must be a non-empty GUID.");

    public static readonly Error InvalidAccountHolderName =
        Error.Validation("Payments.Payouts.InvalidAccountHolderName", "Account holder name is required and must be at most 200 characters.");

    public static readonly Error InvalidBankName =
        Error.Validation("Payments.Payouts.InvalidBankName", "Bank name is required and must be at most 150 characters.");

    public static readonly Error InvalidIban =
        Error.Validation("Payments.Payouts.InvalidIban", "IBAN must be a valid ISO 13616 account number with a valid Mod-97 checksum.");

    public static readonly Error InvalidSwiftBic =
        Error.Validation("Payments.Payouts.InvalidSwiftBic", "SWIFT/BIC must be 8 or 11 alphanumeric characters when provided.");

    public static readonly Error InvalidCoolingOffPeriod =
        Error.Validation("Payments.Payouts.InvalidCoolingOffPeriod", "Cooling-off period cannot be negative.");

    public static readonly Error BankAccountNotFound =
        Error.NotFound("Payments.Payouts.BankAccountNotFound", "No payout bank account is registered for this vendor.");

    public static readonly Error VendorPayoutHeld =
        Error.Conflict(
            "Payments.Payouts.VendorPayoutHeld",
            "Vendor payouts and escrow releases are currently held due to store suspension.");

    public static readonly Error FourEyesViolation =
        Error.Forbidden(
            "Payments.Payouts.FourEyesViolation",
            "Approver must be different from the batch reviewer and builder.");

    public static readonly Error DuplicateVendorInBatch =
        Error.Conflict(
            "Payments.Payouts.DuplicateVendorInBatch",
            "Each vendor may appear at most once in a payout batch.");

    public static readonly Error NoEligibleVendors =
        Error.Validation(
            "Payments.Payouts.NoEligibleVendors",
            "Payout batch must contain at least one eligible vendor.");

    public static readonly Error BatchNotReviewed =
        Error.Conflict(
            "Payments.Payouts.BatchNotReviewed",
            "Payout batch must be reviewed before it can be approved.");

    public static readonly Error InvalidStatusTransition =
        Error.Conflict(
            "Payments.Payouts.InvalidStatusTransition",
            "Payout batch cannot transition from its current status.");

    public static readonly Error PayoutLineNotFound =
        Error.NotFound(
            "Payments.Payouts.PayoutLineNotFound",
            "Payout line was not found in this batch.");

    public static readonly Error PayoutLineAlreadyFinalized =
        Error.Conflict(
            "Payments.Payouts.PayoutLineAlreadyFinalized",
            "Payout line has already been finalized.");

    public static readonly Error InvalidActorId =
        Error.Validation(
            "Payments.Payouts.InvalidActorId",
            "Actor identifier must be a non-empty GUID.");

    public static readonly Error InvalidIdempotencyKey =
        Error.Validation(
            "Payments.Payouts.InvalidIdempotencyKey",
            "Payout batch idempotency key is required and must be at most 128 characters.");

    public static readonly Error CurrencyMismatch =
        Error.Validation(
            "Payments.Payouts.CurrencyMismatch",
            "All amounts in a payout batch must share the batch currency.");

    public static readonly Error BankAccountVendorMismatch =
        Error.Validation(
            "Payments.Payouts.BankAccountVendorMismatch",
            "Bank account does not belong to the candidate vendor.");

    public static readonly Error AmountOverflow =
        Error.Validation(
            "Payments.Payouts.AmountOverflow",
            "Payout batch total exceeds the maximum supported amount.");

    public static readonly Error InvalidBankTransferReference =
        Error.Validation(
            "Payments.Payouts.InvalidBankTransferReference",
            "Bank transfer reference is required and must be at most 128 characters.");

    public static readonly Error InvalidFailureReason =
        Error.Validation(
            "Payments.Payouts.InvalidFailureReason",
            "Payout failure reason is required and must be at most 500 characters.");

    public static readonly Error BatchNotFound =
        Error.NotFound(
            "Payments.Payouts.BatchNotFound",
            "Payout batch was not found.");
}
