namespace Orbit.Modules.Vendors.Contracts.IntegrationEvents;

public sealed record VendorApplicationSubmittedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ApplicationId,
    Guid ApplicantUserId,
    string BusinessName);
