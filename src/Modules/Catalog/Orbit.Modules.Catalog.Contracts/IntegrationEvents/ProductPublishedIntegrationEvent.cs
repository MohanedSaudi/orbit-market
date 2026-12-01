namespace Orbit.Modules.Catalog.Contracts.IntegrationEvents;

public sealed record PublishedVariantItem(
    Guid VariantId,
    string Sku,
    string TitleAr,
    string TitleEn);

public sealed record ProductPublishedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ProductId,
    Guid StoreId,
    Guid CategoryId,
    string TitleAr,
    string TitleEn,
    IReadOnlyList<PublishedVariantItem> Variants);
