namespace Orbit.Modules.Vendors.Contracts.IntegrationEvents;

public sealed record VendorReinstatedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid StoreId);
