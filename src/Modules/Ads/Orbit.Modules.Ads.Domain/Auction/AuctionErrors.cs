using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Auction;

internal static class AuctionErrors
{
    public static readonly Error InvalidQualityScore = Error.Validation(
        "Ads.Auction.InvalidQualityScore",
        "Quality score must be greater than 0 and at most 1.");

    public static readonly Error InvalidQualitySignal = Error.Validation(
        "Ads.Auction.InvalidQualitySignal",
        "Quality score signals must be between 0 and 1.");

    public static readonly Error InvalidQualityWeights = Error.Validation(
        "Ads.Auction.InvalidQualityWeights",
        "Quality score weights must be non-negative and sum to 1.");

    public static readonly Error InvalidSlotCount = Error.Validation(
        "Ads.Auction.InvalidSlotCount",
        "Requested slot count must be at least 1.");

    public static readonly Error InvalidTokenTtl = Error.Validation(
        "Ads.Auction.InvalidTokenTtl",
        "Click token lifetime must be strictly positive.");

    public static readonly Error InvalidReservePrice = Error.Validation(
        "Ads.Auction.InvalidReservePrice",
        "Reserve price must be strictly positive when specified.");

    public static readonly Error CurrencyMismatch = Error.Validation(
        "Ads.Auction.CurrencyMismatch",
        "All auction candidates and reserve price must share the same currency.");

    public static readonly Error DuplicateCandidate = Error.Validation(
        "Ads.Auction.DuplicateCandidate",
        "A campaign may appear only once per auction.");

    public static readonly Error InvalidClickToken = Error.Validation(
        "Ads.Auction.InvalidClickToken",
        "Click token is malformed or failed signature verification.");

    public static readonly Error ExpiredClickToken = Error.Validation(
        "Ads.Auction.ExpiredClickToken",
        "Click token has expired.");
}
