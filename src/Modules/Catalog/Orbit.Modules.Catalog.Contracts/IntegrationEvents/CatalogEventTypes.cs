namespace Orbit.Modules.Catalog.Contracts.IntegrationEvents;

public static class CatalogEventTypes
{
    public const string ProductSubmitted = "catalog.product-submitted";
    public const string ProductRejected = "catalog.product-rejected";
    public const string ProductPublished = "catalog.product-published";
    public const string ProductUnpublished = "catalog.product-unpublished";
    public const string ProductChanged = "catalog.product-changed";
}
