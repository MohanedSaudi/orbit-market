using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Ledger;

internal static class LedgerErrors
{
    public static readonly Error InvalidAccountCode =
        Error.Validation("Ledger.InvalidAccountCode", "Ledger account code is required and must be at most 128 characters.");

    public static readonly Error InvalidAccountName =
        Error.Validation("Ledger.InvalidAccountName", "Ledger account name is required and must be at most 200 characters.");

    public static readonly Error InvalidOwnerId =
        Error.Validation("Ledger.InvalidOwnerId", "Ledger account owner identifier cannot be an empty GUID.");

    public static readonly Error InvalidReference =
        Error.Validation("Ledger.InvalidReference", "Journal entry reference type and reference identifier are required.");

    public static readonly Error InvalidIdempotencyKey =
        Error.Validation("Ledger.InvalidIdempotencyKey", "Journal entry idempotency key is required and must be at most 128 characters.");

    public static readonly Error InvalidDescription =
        Error.Validation("Ledger.InvalidDescription", "Journal entry description is required and must be at most 500 characters.");

    public static readonly Error InsufficientLines =
        Error.Validation("Ledger.InsufficientLines", "A journal entry must contain at least two lines.");

    public static readonly Error InvalidLineAmount =
        Error.Validation("Ledger.InvalidLineAmount", "Each journal line amount must be greater than zero.");

    public static readonly Error InvalidLineMemo =
        Error.Validation("Ledger.InvalidLineMemo", "Journal line memo must be at most 256 characters.");

    public static readonly Error CurrencyMismatch =
        Error.Validation("Ledger.CurrencyMismatch", "All lines in a journal entry must use the same currency.");

    public static readonly Error UnbalancedEntry =
        Error.Validation("Ledger.UnbalancedEntry", "Journal entry total debits must equal total credits.");

    public static readonly Error AmountOverflow =
        Error.Validation("Ledger.AmountOverflow", "Journal entry total exceeds supported range.");

    public static readonly Error CannotReverseReversal =
        Error.Conflict("Ledger.CannotReverseReversal", "Cannot reverse a journal entry that is itself a reversal.");

    public static readonly Error ImbalancedTrialBalance =
        Error.Failure("Ledger.ImbalancedTrialBalance", "Trial balance total debits do not equal total credits.");
}
