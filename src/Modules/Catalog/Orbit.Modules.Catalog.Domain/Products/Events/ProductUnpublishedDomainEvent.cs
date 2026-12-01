using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.Products.Events;

internal sealed record ProductUnpublishedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    ProductId ProductId,
    Guid StoreId,
    string Reason,
    IReadOnlyList<VariantId> VariantIds) : DomainEvent(EventId, OccurredAt);
