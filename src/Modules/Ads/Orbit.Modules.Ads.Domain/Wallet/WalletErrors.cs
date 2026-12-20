using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Wallet;

internal static class WalletErrors
{
    public static readonly Error NotFound = Error.NotFound(
        "Ads.Wallet.NotFound",
        "Ad wallet was not found.");

    public static readonly Error AlreadyExists = Error.Conflict(
        "Ads.Wallet.AlreadyExists",
        "An ad wallet already exists for this store.");

    public static readonly Error InvalidStoreId = Error.Validation(
        "Ads.Wallet.InvalidStoreId",
        "Store ID must be a valid non-empty identifier.");

    public static readonly Error NonPositiveAmount = Error.Validation(
        "Ads.Wallet.NonPositiveAmount",
        "Wallet amount must be strictly positive.");

    public static readonly Error CurrencyMismatch = Error.Validation(
        "Ads.Wallet.CurrencyMismatch",
        "Currency must match the ad wallet currency.");

    public static readonly Error InsufficientBalance = Error.Conflict(
        "Ads.Wallet.InsufficientBalance",
        "Ad wallet does not have sufficient balance for this debit.");

    public static readonly Error InvalidReference = Error.Validation(
        "Ads.Wallet.InvalidReference",
        "A non-empty reference within length limits is required.");

    public static readonly Error SalesBalanceInsufficient = Error.Conflict(
        "Ads.Wallet.SalesBalanceInsufficient",
        "Vendor sales balance is insufficient for the requested transfer.");

    public static readonly Error TopUpInitiationFailed = Error.Failure(
        "Ads.Wallet.TopUpInitiationFailed",
        "Unable to initiate payment for the ad wallet top-up.");

    public static readonly Error ConcurrencyConflict = Error.Conflict(
        "Ads.Wallet.ConcurrencyConflict",
        "Ad wallet was modified concurrently; please retry.");

    public static readonly Error StoreNotActive = Error.Forbidden(
        "Ads.Wallet.StoreNotActive",
        "Store must be active to manage its ad wallet.");
}
