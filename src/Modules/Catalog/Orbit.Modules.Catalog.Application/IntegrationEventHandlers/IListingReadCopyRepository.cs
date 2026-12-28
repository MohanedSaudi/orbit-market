namespace Orbit.Modules.Catalog.Application.IntegrationEventHandlers;

internal enum ListingReadCopyUpdateStatus
{
    Updated = 0,
    IgnoredStale = 1,
    NotFound = 2
}

internal sealed record ListingReadCopyUpdateResult(
    ListingReadCopyUpdateStatus Status,
    Guid? ProductId,
    Guid? StoreId,
    Guid? CategoryId,
    long ExistingAggregateVersion);

internal interface IListingReadCopyRepository
{
    Task<ListingReadCopyUpdateResult> ApplyPriceChangeAsync(
        Guid skuId,
        Guid storeId,
        long newUnitPriceMinorUnits,
        string currencyCode,
        long aggregateVersion,
        CancellationToken cancellationToken);

    Task<ListingReadCopyUpdateResult> ApplyStockAvailabilityAsync(
        Guid skuId,
        Guid storeId,
        int availableAfter,
        long aggregateVersion,
        CancellationToken cancellationToken);

    Task<ListingReadCopyUpdateResult> ApplyReviewPublishedAsync(
        Guid productId,
        Guid storeId,
        Guid reviewId,
        int rating,
        CancellationToken cancellationToken);
}
