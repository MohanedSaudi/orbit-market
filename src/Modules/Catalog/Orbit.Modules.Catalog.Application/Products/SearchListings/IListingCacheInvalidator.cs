namespace Orbit.Modules.Catalog.Application.Products.SearchListings;

internal static class ListingCacheTags
{
    public const string AllListings = "catalog:tag:listings";
    public const string CategoryTree = "catalog:tag:category-tree";

    public static string ForCategory(Guid categoryId) => $"catalog:tag:category:{categoryId:D}";

    public static string ForStore(Guid storeId) => $"catalog:tag:store:{storeId:D}";

    public static string ForProduct(Guid productId) => $"catalog:tag:product:{productId:D}";
}

internal interface IListingCacheInvalidator
{
    Task<long> InvalidateTagsAsync(
        IReadOnlyCollection<string> tags,
        CancellationToken cancellationToken);

    Task<long> InvalidateProductAsync(
        Guid productId,
        Guid storeId,
        Guid? categoryId,
        CancellationToken cancellationToken);
}
