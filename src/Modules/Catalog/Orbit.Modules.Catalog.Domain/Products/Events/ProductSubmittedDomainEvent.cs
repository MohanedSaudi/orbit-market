using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Domain.Categories;

namespace Orbit.Modules.Catalog.Domain.Products.Events;

internal sealed record ProductSubmittedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    ProductId ProductId,
    Guid StoreId,
    CategoryId CategoryId,
    LocalizedText Title) : DomainEvent(EventId, OccurredAt);
