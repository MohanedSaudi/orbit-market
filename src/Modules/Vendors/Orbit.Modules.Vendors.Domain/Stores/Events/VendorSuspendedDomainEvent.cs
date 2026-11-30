using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Domain.Stores.Events;

internal sealed record VendorSuspendedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    StoreId StoreId,
    string Reason) : DomainEvent(EventId, OccurredAt);
