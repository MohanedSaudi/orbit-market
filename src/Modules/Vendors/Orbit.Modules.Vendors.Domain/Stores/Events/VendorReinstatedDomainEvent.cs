using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Stores.Events;

internal sealed record VendorReinstatedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    StoreId StoreId) : DomainEvent(EventId, OccurredAt);
