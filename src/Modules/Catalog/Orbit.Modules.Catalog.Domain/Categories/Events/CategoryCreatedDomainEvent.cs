using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Domain.Categories.Events;

internal sealed record CategoryCreatedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    CategoryId CategoryId,
    LocalizedText Name,
    string Slug,
    CategoryId? ParentId) : DomainEvent(EventId, OccurredAt);
