namespace Orbit.Modules.Vendors.Contracts.IntegrationEvents;

public sealed record VendorSuspendedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid StoreId,
    string Reason);
