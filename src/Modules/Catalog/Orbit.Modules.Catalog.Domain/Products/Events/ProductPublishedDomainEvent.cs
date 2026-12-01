using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Domain.Categories;

namespace Orbit.Modules.Catalog.Domain.Products.Events;

internal sealed record PublishedVariantSnapshot(
    VariantId VariantId,
    string Sku,
    LocalizedText Title);

internal sealed record ProductPublishedDomainEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    ProductId ProductId,
    Guid StoreId,
    CategoryId CategoryId,
    LocalizedText Title,
    IReadOnlyList<string> VariantSkus,
    IReadOnlyList<PublishedVariantSnapshot> Variants) : DomainEvent(EventId, OccurredAt);
