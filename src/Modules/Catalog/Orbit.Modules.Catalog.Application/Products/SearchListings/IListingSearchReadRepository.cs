using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Products.SearchListings;

internal sealed record ListingSearchCriteria(
    string? RawQuery,
    string? NormalizedQuery,
    string? LowerQuery,
    string? NormalizedLikePattern,
    string? LowerLikePattern,
    Guid? CategoryId,
    string? NormalizedBrand,
    long? MinPriceMinor,
    long? MaxPriceMinor,
    decimal? MinRating,
    ListingSortBy SortBy,
    ListingSearchCursor? Cursor,
    int Limit);

internal sealed record ListingSearchRow(
    ListingSummaryDto Listing,
    long? RelevanceScore,
    long PriceSortValue);

internal interface IListingSearchReadRepository
{
    Task<IReadOnlyList<ListingSearchRow>> SearchAsync(
        ListingSearchCriteria criteria,
        CancellationToken cancellationToken);
}
