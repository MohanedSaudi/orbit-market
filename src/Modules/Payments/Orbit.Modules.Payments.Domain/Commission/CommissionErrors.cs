using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Commission;

internal static class CommissionErrors
{
    public static readonly Error InvalidCategoryId = Error.Validation(
        "Commission.InvalidCategoryId",
        "Category identifier must be a non-empty GUID.");

    public static readonly Error InvalidVendorId = Error.Validation(
        "Commission.InvalidVendorId",
        "Vendor identifier must be a non-empty GUID.");

    public static readonly Error InvalidActorId = Error.Validation(
        "Commission.InvalidActorId",
        "Actor identifier must be a non-empty GUID.");

    public static readonly Error InvalidCategoryName = Error.Validation(
        "Commission.InvalidCategoryName",
        $"Category name must be at most {CategoryCommissionRate.MaxCategoryNameLength} characters.");

    public static readonly Error InvalidBaseRate = Error.Validation(
        "Commission.InvalidBaseRate",
        "Category base commission rate must be between 0 and 1.");

    public static readonly Error InvalidFloorRate = Error.Validation(
        "Commission.InvalidFloorRate",
        "Global commission floor rate must be between 0 and 1.");

    public static readonly Error InvalidReductionRate = Error.Validation(
        "Commission.InvalidReductionRate",
        "Commission reduction rate must be between 0 and 1.");

    public static readonly Error InvalidEffectiveRate = Error.Validation(
        "Commission.InvalidEffectiveRate",
        "Effective commission rate must be between 0 and 1.");

    public static readonly Error InvalidMinItemFee = Error.Validation(
        "Commission.InvalidMinItemFee",
        "Minimum item commission fee cannot be negative.");

    public static readonly Error CurrencyMismatch = Error.Validation(
        "Commission.CurrencyMismatch",
        "Minimum item fee currency must match the line net amount currency.");

    public static readonly Error InvalidTierName = Error.Validation(
        "Commission.InvalidTierName",
        $"Tier name is required and must be at most {VendorCommissionProfile.MaxTierOrPlanLength} characters.");

    public static readonly Error InvalidPlanName = Error.Validation(
        "Commission.InvalidPlanName",
        $"Plan name is required and must be at most {VendorCommissionProfile.MaxTierOrPlanLength} characters.");
}
