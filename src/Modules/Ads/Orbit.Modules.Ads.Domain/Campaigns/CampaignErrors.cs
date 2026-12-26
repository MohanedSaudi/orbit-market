using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Campaigns;

internal static class CampaignErrors
{
    public static readonly Error NotFound = Error.NotFound(
        "Ads.Campaign.NotFound",
        "Ad campaign was not found.");

    public static readonly Error InvalidStoreId = Error.Validation(
        "Ads.Campaign.InvalidStoreId",
        "Store ID must be a valid non-empty identifier.");

    public static readonly Error InvalidName = Error.Validation(
        "Ads.Campaign.InvalidName",
        "Campaign name must be non-empty and within length limits.");

    public static readonly Error NonPositiveBid = Error.Validation(
        "Ads.Campaign.NonPositiveBid",
        "Campaign CPC bid must be strictly positive.");

    public static readonly Error NonPositiveDailyBudget = Error.Validation(
        "Ads.Campaign.NonPositiveDailyBudget",
        "Campaign daily budget limit must be strictly positive.");

    public static readonly Error CurrencyMismatch = Error.Validation(
        "Ads.Campaign.CurrencyMismatch",
        "Bid, daily budget, and spend amounts must share the same currency.");

    public static readonly Error BidExceedsDailyBudget = Error.Validation(
        "Ads.Campaign.BidExceedsDailyBudget",
        "Campaign max CPC bid cannot exceed its daily budget limit.");

    public static readonly Error InvalidTargeting = Error.Validation(
        "Ads.Campaign.InvalidTargeting",
        "Campaign targeting must include at least one valid product, category, or keyword.");

    public static readonly Error InvalidPauseReason = Error.Validation(
        "Ads.Campaign.InvalidPauseReason",
        "A non-empty reason within length limits is required to pause a campaign.");

    public static readonly Error InvalidStatusTransition = Error.Conflict(
        "Ads.Campaign.InvalidStatusTransition",
        "Campaign cannot transition from its current status.");

    public static readonly Error DailyBudgetExceeded = Error.Conflict(
        "Ads.Campaign.DailyBudgetExceeded",
        "Requested click charge exceeds the remaining daily budget.");

    public static readonly Error DailyBudgetExhausted = Error.Conflict(
        "Ads.Campaign.DailyBudgetExhausted",
        "Campaign daily budget is exhausted for the current budget date.");

    public static readonly Error InvalidSpendAmount = Error.Validation(
        "Ads.Campaign.InvalidSpendAmount",
        "Click spend amount must be strictly positive.");

    public static readonly Error StoreNotActive = Error.Forbidden(
        "Ads.Campaign.StoreNotActive",
        "Only active stores may create or manage advertising campaigns.");
}
