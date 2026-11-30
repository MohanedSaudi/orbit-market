using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Domain.Applications.Events;

internal sealed record VendorApprovedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    VendorApplicationId ApplicationId,
    StoreId StoreId,
    Guid OwnerUserId,
    string StoreName) : DomainEvent(EventId, OccurredAt);
