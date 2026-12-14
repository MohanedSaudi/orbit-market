namespace Orbit.Modules.Payments.Domain.Payouts;

internal enum PayoutBatchStatus
{
    Built = 0,
    Reviewed = 1,
    Approved = 2,
    Sending = 3,
    Completed = 4,
    PartiallyFailed = 5,
    Failed = 6,
}

internal enum PayoutLineStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2,
}

internal enum PayoutSkipReason
{
    VendorSuspended = 0,
    MissingBankAccount = 1,
    BankAccountCurrencyMismatch = 2,
    BankAccountCoolingOff = 3,
    BelowMinimumThreshold = 4,
}
