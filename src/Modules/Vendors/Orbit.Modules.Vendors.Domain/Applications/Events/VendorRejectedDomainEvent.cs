using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Applications.Events;

internal sealed record VendorRejectedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    VendorApplicationId ApplicationId,
    Guid ApplicantUserId,
    string Reason) : DomainEvent(EventId, OccurredAt);
