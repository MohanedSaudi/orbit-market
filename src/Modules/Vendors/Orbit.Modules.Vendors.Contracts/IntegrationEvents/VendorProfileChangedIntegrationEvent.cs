namespace Orbit.Modules.Vendors.Contracts.IntegrationEvents;

public sealed record VendorProfileChangedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid StoreId,
    string Name,
    string? NameAr);
