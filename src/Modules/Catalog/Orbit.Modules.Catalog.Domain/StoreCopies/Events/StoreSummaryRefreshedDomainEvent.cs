using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.StoreCopies.Events;

internal sealed record StoreSummaryRefreshedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    StoreSummaryId StoreId,
    string Name,
    string? NameAr,
    bool IsActive) : DomainEvent(EventId, OccurredAt);
