using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.Products.Events;

internal sealed record ProductRejectedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    ProductId ProductId,
    Guid StoreId,
    Guid ReviewerUserId,
    string Reason) : DomainEvent(EventId, OccurredAt);
