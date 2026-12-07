using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Promotions;

internal static class PromotionErrors
{
    public static readonly Error NotFound = Error.NotFound(
        "Pricing.Promotion.NotFound",
        "Promotion was not found.");

    public static readonly Error Inactive = Error.Validation(
        "Pricing.Promotion.Inactive",
        "Promotion is not active.");

    public static readonly Error NotInEffectiveWindow = Error.Validation(
        "Pricing.Promotion.NotInEffectiveWindow",
        "Promotion is outside its effective date window.");

    public static readonly Error BudgetExhausted = Error.Conflict(
        "Pricing.Promotion.BudgetExhausted",
        "Vendor promotion total budget cap has been reached.");

    public static readonly Error BudgetCurrencyMismatch = Error.Validation(
        "Pricing.Promotion.BudgetCurrencyMismatch",
        "Promotion budget currency must match the requested currency.");

    public static readonly Error InvalidBudget = Error.Validation(
        "Pricing.Promotion.InvalidBudget",
        "Promotion total budget must be positive when specified.");

    public static readonly Error InvalidPromotion = Error.Validation(
        "Pricing.Promotion.InvalidPromotion",
        "Promotion configuration is invalid.");

    public static readonly Error DuplicatePromotion = Error.Validation(
        "Pricing.Promotion.DuplicatePromotion",
        "Duplicate promotion IDs are not permitted in a single budget reservation request.");

    public static readonly Error UsageAlreadyExists = Error.Conflict(
        "Pricing.Promotion.UsageAlreadyExists",
        "Promotion budget has already been reserved for this order group.");

    public static readonly Error AlreadyReverted = Error.Conflict(
        "Pricing.Promotion.AlreadyReverted",
        "Promotion budget usage has already been reverted.");

    public static readonly Error InvalidRevertReason = Error.Validation(
        "Pricing.Promotion.InvalidRevertReason",
        "A non-empty reason is required to revert promotion budget usage.");

    public static readonly Error BudgetRevertFailed = Error.Conflict(
        "Pricing.Promotion.BudgetRevertFailed",
        "Unable to atomically revert vendor promotion budget spend.");

    public static readonly Error PlatformSubsidyNotPermitted = Error.Validation(
        "Pricing.Promotion.PlatformSubsidyNotPermitted",
        "Platform-funded subsidies are not permitted; promotions must be vendor-funded.");

    public static readonly Error UnauthorizedStoreAction = Error.Forbidden(
        "Pricing.Promotion.UnauthorizedStoreAction",
        "Actor is not authorized to manage promotions for this store.");

    public static readonly Error UnauthorizedSkuScope = Error.Validation(
        "Pricing.Promotion.UnauthorizedSkuScope",
        "Promotion target SKUs must belong to the vendor's store.");

    public static readonly Error CampaignNotFound = Error.NotFound(
        "Pricing.Campaign.NotFound",
        "Platform campaign was not found.");

    public static readonly Error CampaignInactive = Error.Validation(
        "Pricing.Campaign.Inactive",
        "Platform campaign is not active.");

    public static readonly Error CampaignWindowExceeded = Error.Validation(
        "Pricing.Campaign.WindowExceeded",
        "Opt-in promotion window must stay within the platform campaign effective window.");

    public static readonly Error InvalidCampaign = Error.Validation(
        "Pricing.Campaign.Invalid",
        "Platform campaign configuration is invalid.");

    public static readonly Error AlreadyOptedIn = Error.Conflict(
        "Pricing.Promotion.AlreadyOptedIn",
        "Store has already opted in to this platform campaign.");

    public static readonly Error AlreadyExpired = Error.Conflict(
        "Pricing.Promotion.AlreadyExpired",
        "Promotion has already expired.");

    public static readonly Error NotExpiredYet = Error.Validation(
        "Pricing.Promotion.NotExpiredYet",
        "Promotion end date has not passed yet.");
}
