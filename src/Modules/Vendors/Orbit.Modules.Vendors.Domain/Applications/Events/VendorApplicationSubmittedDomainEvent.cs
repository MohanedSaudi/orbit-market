using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Applications.Events;

internal sealed record VendorApplicationSubmittedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    VendorApplicationId ApplicationId,
    Guid ApplicantUserId,
    string BusinessName) : DomainEvent(EventId, OccurredAt);
