using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Stores.Events;

internal sealed record VendorProfileChangedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    StoreId StoreId,
    string Name,
    string? NameAr) : DomainEvent(EventId, OccurredAt);
