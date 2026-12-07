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
}
