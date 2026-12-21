using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Products.SearchListings;

internal sealed class SearchListingsQueryHandler(
    IListingSearchReadRepository readRepository,
    ILogger<SearchListingsQueryHandler> logger,
    IAdsSponsoredSlotsGateway? adsGateway = null) : IQueryHandler<SearchListingsQuery, SearchListingsResponse>
{
    public async Task<Result<SearchListingsResponse>> HandleAsync(
        SearchListingsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string normalizedQuery = request.NormalizedQuery;
        bool hasQuery = !string.IsNullOrEmpty(normalizedQuery);
        string? rawQuery = hasQuery ? request.Query!.Trim() : null;
        string? lowerQuery = hasQuery ? rawQuery!.ToLowerInvariant() : null;

        if (!ListingSearchCursor.TryParseSortBy(request.SortBy, hasQuery, out ListingSortBy sortBy))
        {
            return Error.Validation(
                "Catalog.Search.InvalidSortBy",
                "SortBy must be one of: relevance, newest, price_asc, price_desc, rating_desc.");
        }

        ListingSearchCursor? decodedCursor = null;
        if (!string.IsNullOrWhiteSpace(request.Cursor)
            && !ListingSearchCursor.TryDecode(request.Cursor, sortBy, out decodedCursor))
        {
            return Error.Validation(
                "Catalog.Search.InvalidCursor",
                "Cursor is malformed or does not match the active sort order.");
        }

        string normalizedBrand = request.NormalizedBrand;
        string canonicalSort = ListingSearchCursor.ToCanonicalSortName(sortBy);

        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.search_listings");
        activity?.SetTag("orbit.catalog.search.sort", canonicalSort);
        activity?.SetTag("orbit.catalog.search.has_query", hasQuery);
        activity?.SetTag("orbit.catalog.search.page_size", request.PageSize);

        long startTimestamp = Stopwatch.GetTimestamp();

        ListingSearchCriteria criteria = new(
            RawQuery: rawQuery,
            NormalizedQuery: hasQuery ? normalizedQuery : null,
            LowerQuery: lowerQuery,
            NormalizedLikePattern: hasQuery ? ArabicTextNormalizer.EscapeLikePattern(normalizedQuery) : null,
            LowerLikePattern: hasQuery ? ArabicTextNormalizer.EscapeLikePattern(lowerQuery!) : null,
            CategoryId: request.CategoryId,
            NormalizedBrand: string.IsNullOrEmpty(normalizedBrand) ? null : normalizedBrand,
            MinPriceMinor: request.MinPriceMinor,
            MaxPriceMinor: request.MaxPriceMinor,
            MinRating: request.MinRating,
            SortBy: sortBy,
            Cursor: decodedCursor,
            Limit: request.PageSize + 1);

        IReadOnlyList<ListingSearchRow> rows = await readRepository
            .SearchAsync(criteria, cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<SponsoredSlotItem>? sponsoredSlots = null;
        IReadOnlyList<SponsoredBannerItem>? sponsoredBanners = null;
        if (adsGateway is not null)
        {
            SponsoredPlacementResult sponsored = await adsGateway
                .GetSponsoredContentAsync(
                    rawQuery,
                    request.CategoryId,
                    bannerSlotCode: null,
                    request.PageSize,
                    cancellationToken)
                .ConfigureAwait(false);

            sponsoredSlots = sponsored.Slots;
            sponsoredBanners = sponsored.Banners;
            activity?.SetTag("orbit.catalog.search.sponsored_count", sponsored.Slots.Count);
            activity?.SetTag("orbit.catalog.search.ads_degraded", sponsored.Degraded);
        }

        bool hasMore = rows.Count > request.PageSize;
        IReadOnlyList<ListingSearchRow> pageRows = hasMore ? [.. rows.Take(request.PageSize)] : rows;
        IReadOnlyList<ListingSummaryDto> items = [.. pageRows.Select(static r => r.Listing)];

        string? nextCursor = null;
        if (hasMore && pageRows.Count > 0)
        {
            ListingSearchRow last = pageRows[^1];
            nextCursor = ListingSearchCursor.Encode(CreateCursor(sortBy, last));
        }

        double durationMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
        bool hasFilters = request.CategoryId.HasValue
            || !string.IsNullOrEmpty(normalizedBrand)
            || request.MinPriceMinor.HasValue
            || request.MaxPriceMinor.HasValue
            || request.MinRating.HasValue;

        activity?.SetTag("orbit.catalog.search.result_count", items.Count);
        SearchListingsTelemetry.SearchDurationMs.Record(
            durationMs,
            new KeyValuePair<string, object?>("sort", canonicalSort),
            new KeyValuePair<string, object?>("has_query", hasQuery));
        SearchListingsTelemetry.SearchRequests.Add(
            1,
            new KeyValuePair<string, object?>("sort", canonicalSort),
            new KeyValuePair<string, object?>("has_query", hasQuery));
        SearchListingsTelemetry.SearchExecuted(logger, canonicalSort, hasQuery, hasFilters, items.Count, durationMs);

        return Result.Success(new SearchListingsResponse(items, nextCursor, hasMore, canonicalSort, sponsoredSlots, sponsoredBanners));
    }

    private static ListingSearchCursor CreateCursor(ListingSortBy sortBy, ListingSearchRow row) => sortBy switch
    {
        ListingSortBy.Relevance => new ListingSearchCursor(sortBy, row.RelevanceScore ?? 0L, null, null, row.Listing.ProductId),
        ListingSortBy.Newest => new ListingSearchCursor(sortBy, null, null, row.Listing.PublishedAt ?? DateTimeOffset.UnixEpoch, row.Listing.ProductId),
        ListingSortBy.PriceAsc or ListingSortBy.PriceDesc => new ListingSearchCursor(sortBy, row.PriceSortValue, null, null, row.Listing.ProductId),
        ListingSortBy.RatingDesc => new ListingSearchCursor(sortBy, null, row.Listing.RatingAverage, null, row.Listing.ProductId),
        _ => new ListingSearchCursor(ListingSortBy.Newest, null, null, row.Listing.PublishedAt ?? DateTimeOffset.UnixEpoch, row.Listing.ProductId)
    };
}
