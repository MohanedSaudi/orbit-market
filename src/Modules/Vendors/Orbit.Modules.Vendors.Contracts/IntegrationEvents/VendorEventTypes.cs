namespace Orbit.Modules.Vendors.Contracts.IntegrationEvents;

public static class VendorEventTypes
{
    public const string VendorApplicationSubmitted = "vendors.vendor-application-submitted";
    public const string VendorApproved = "vendors.vendor-approved";
    public const string VendorRejected = "vendors.vendor-rejected";
    public const string VendorSuspended = "vendors.vendor-suspended";
    public const string VendorReinstated = "vendors.vendor-reinstated";
    public const string VendorProfileChanged = "vendors.vendor-profile-changed";
    public const string StaffInvited = "vendors.staff-invited";
    public const string VendorTierChanged = "vendors.vendor-tier-changed";
    public const string VendorTierDowngradeWarning = "vendors.vendor-tier-downgrade-warning";
    public const string VendorPlanChanged = "vendors.vendor-plan-changed";
}
