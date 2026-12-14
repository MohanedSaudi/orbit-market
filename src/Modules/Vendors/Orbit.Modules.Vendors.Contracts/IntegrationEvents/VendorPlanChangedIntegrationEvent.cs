namespace Orbit.Modules.Vendors.Contracts.IntegrationEvents;

public sealed record VendorPlanChangedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid StoreId,
    string PreviousPlan,
    string NewPlan,
    decimal CommissionReductionRate);
