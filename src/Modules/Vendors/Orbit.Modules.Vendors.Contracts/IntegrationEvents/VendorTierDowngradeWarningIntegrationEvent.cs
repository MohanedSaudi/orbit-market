namespace Orbit.Modules.Vendors.Contracts.IntegrationEvents;

public sealed record VendorTierDowngradeWarningIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid StoreId,
    string CurrentTier,
    string QualifiedTier,
    DateTimeOffset GraceEndsAt);
