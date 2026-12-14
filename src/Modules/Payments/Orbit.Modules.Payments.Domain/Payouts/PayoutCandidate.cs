using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Payouts;

internal sealed record PayoutCandidate(
    Guid VendorId,
    Money AvailableBalance,
    BankAccount? BankAccount,
    bool IsSuspended)
{
    public static PayoutCandidate From(
        Guid vendorId,
        Money availableBalance,
        BankAccount? bankAccount,
        VendorPayoutHold? payoutHold) =>
        new(vendorId, availableBalance, bankAccount, payoutHold?.IsHeld == true);
}

internal sealed record SkippedPayoutVendor(
    Guid VendorId,
    Money AvailableBalance,
    PayoutSkipReason Reason);
