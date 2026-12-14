using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Plans;

internal static class PlanErrors
{
    public static readonly Error StoreRequired = Error.Validation("Vendors.Plan.StoreRequired", "Store id is required.");
    public static readonly Error MonthlyFeeRequired = Error.Validation("Vendors.Plan.MonthlyFeeRequired", "A positive monthly fee is required for the Pro plan.");
    public static readonly Error InvalidCommissionReduction = Error.Validation("Vendors.Plan.InvalidCommissionReduction", "Pro commission reduction must be between 0 and 1 (exclusive).");
    public static readonly Error AlreadySubscribedToPro = Error.Conflict("Vendors.Plan.AlreadySubscribedToPro", "Store is already subscribed to the Pro plan.");
    public static readonly Error NotSubscribedToPro = Error.Conflict("Vendors.Plan.NotSubscribedToPro", "Store does not have an active Pro subscription.");
}
