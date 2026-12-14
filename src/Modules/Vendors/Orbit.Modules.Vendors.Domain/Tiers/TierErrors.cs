using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Tiers;

internal static class TierErrors
{
    public static readonly Error StoreRequired = Error.Validation("Vendors.Tier.StoreRequired", "Store id is required.");
    public static readonly Error MetricsRequired = Error.Validation("Vendors.Tier.MetricsRequired", "Rolling metrics snapshot is required.");
    public static readonly Error PolicyRequired = Error.Validation("Vendors.Tier.PolicyRequired", "Tier policy is required.");
    public static readonly Error InvalidMetrics = Error.Validation("Vendors.Tier.InvalidMetrics", "Metric counters cannot be negative.");
    public static readonly Error InvalidRating = Error.Validation("Vendors.Tier.InvalidRating", "Average rating must be between 0 and 5.");
    public static readonly Error InvalidWindow = Error.Validation("Vendors.Tier.InvalidWindow", "Rolling window must be positive.");
    public static readonly Error WindowMismatch = Error.Validation("Vendors.Tier.WindowMismatch", "Metrics rolling window does not match tier policy.");
    public static readonly Error InvalidPolicy = Error.Validation("Vendors.Tier.InvalidPolicy", "Tier policy thresholds or grace settings are invalid.");
}
