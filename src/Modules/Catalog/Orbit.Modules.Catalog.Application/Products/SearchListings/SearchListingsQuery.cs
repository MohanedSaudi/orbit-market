using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Orbit.BuildingBlocks.Application.Caching;
using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Catalog.Application.Products.SearchListings;

internal sealed record SearchListingsQuery(
    string? Query = null,
    Guid? CategoryId = null,
    string? Brand = null,
    long? MinPriceMinor = null,
    long? MaxPriceMinor = null,
    decimal? MinRating = null,
    string? SortBy = null,
    string? Cursor = null,
    int PageSize = 20) : IQuery<SearchListingsResponse>, ICacheableQuery
{
    private const string CacheKeyPrefix = "catalog:listings:search:v1:";
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(60);

    public string CacheKey => BuildCacheKey();

    public TimeSpan? Expiration => DefaultTtl;

    public string NormalizedQuery => ArabicTextNormalizer.Normalize(Query);

    public string NormalizedBrand => ArabicTextNormalizer.Normalize(Brand);

    private string BuildCacheKey()
    {
        string normalizedQuery = NormalizedQuery;
        string normalizedBrand = NormalizedBrand;
        bool hasQuery = !string.IsNullOrEmpty(normalizedQuery);
        string sortName = ListingSearchCursor.TryParseSortBy(SortBy, hasQuery, out ListingSortBy sort)
            ? ListingSearchCursor.ToCanonicalSortName(sort)
            : (SortBy?.Trim().ToUpperInvariant() ?? string.Empty);

        string canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"q={normalizedQuery}|cat={CategoryId?.ToString("N")}|brand={normalizedBrand}|minp={MinPriceMinor}|maxp={MaxPriceMinor}|minr={MinRating?.ToString("F2", CultureInfo.InvariantCulture)}|sort={sortName}|cur={Cursor?.Trim()}|ps={PageSize}");

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        string scope = CategoryId.HasValue ? $"c:{CategoryId.Value:D}:" : "a:";
        return CacheKeyPrefix + scope + Convert.ToHexStringLower(hash);
    }
}
