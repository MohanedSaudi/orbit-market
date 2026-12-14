namespace Orbit.Modules.Vendors.Contracts.IntegrationEvents;

public sealed record VendorTierChangedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid StoreId,
    string PreviousTier,
    string NewTier,
    decimal CommissionReductionRate);
