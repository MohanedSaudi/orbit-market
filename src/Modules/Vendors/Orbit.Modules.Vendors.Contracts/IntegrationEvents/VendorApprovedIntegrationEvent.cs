namespace Orbit.Modules.Vendors.Contracts.IntegrationEvents;

public sealed record VendorApprovedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid StoreId,
    Guid OwnerUserId,
    Guid ApplicationId,
    string StoreName);
