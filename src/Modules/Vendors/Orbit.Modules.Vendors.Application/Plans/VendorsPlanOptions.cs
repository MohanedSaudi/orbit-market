using Orbit.Modules.Vendors.Domain.Plans;

namespace Orbit.Modules.Vendors.Application.Plans;

internal sealed class VendorsPlanOptions
{
    public const string SectionName = "Vendors:Plans";

    public long ProMonthlyFeeMinorUnits { get; set; } = 49_900;

    public string ProCurrencyCode { get; set; } = "EGP";

    public decimal ProCommissionReductionRate { get; set; } = PlanSubscription.DefaultProCommissionReductionRate;
}
