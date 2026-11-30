namespace Orbit.Modules.Vendors.Contracts.IntegrationEvents;

public sealed record VendorRejectedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ApplicationId,
    Guid ApplicantUserId,
    string Reason);
