using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Clicks;

internal static class ClickErrors
{
    public static readonly Error InvalidSessionId = Error.Validation(
        "Ads.Click.InvalidSessionId",
        "A non-empty session identifier within length limits is required.");

    public static readonly Error InvalidClickAmount = Error.Validation(
        "Ads.Click.InvalidClickAmount",
        "Charged click amount must be strictly positive.");

    public static readonly Error InvalidDiscardReason = Error.Validation(
        "Ads.Click.InvalidDiscardReason",
        "Discarded clicks must specify an invalid click validity and non-empty reason.");

    public static readonly Error StaleBudgetDate = Error.Conflict(
        "Ads.Click.StaleBudgetDate",
        "Campaign daily budget has not yet been reset for the current UTC date.");
}
