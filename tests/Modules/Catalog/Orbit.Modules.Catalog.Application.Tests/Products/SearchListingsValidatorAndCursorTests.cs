using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using FluentValidation.Results;

using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Catalog.Application.Tests.TestDoubles;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Tests.Products;

public sealed class SearchListingsValidatorAndCursorTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("أجهزة إلكترونية آمنة", "اجهزه الكترونيه امنه")]
    [InlineData("شاشة ذكية 4K", "شاشه ذكيه 4k")]
    [InlineData("مقهى عربيٌّ أصيل", "مقهي عربي اصيل")]
    [InlineData("هَاتِفٌ   ذَكِيٌّ   أُورْبِت", "هاتف ذكي اوربت")]
    [InlineData("تـطـويـل   الـكـلـمـة", "تطويل الكلمه")]
    [InlineData("  Samsung   Galaxy  ", "samsung galaxy")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void ArabicTextNormalizer_NormalizesVariantsDiacriticsAndWhitespace(string? input, string expected)
    {
        string normalized = ArabicTextNormalizer.Normalize(input);
        Assert.Equal(expected, normalized);
    }

    [Fact]
    public void ArabicTextNormalizer_EscapeLikePattern_EscapesWildcards()
    {
        string pattern = ArabicTextNormalizer.EscapeLikePattern(@"100%_test\val");
        Assert.Equal(@"%100\%\_test\\val%", pattern);
    }

    [Fact]
    public void SearchListingsQuery_CacheKey_IsIdenticalForArabicSpellingVariants()
    {
        Guid categoryId = Guid.CreateVersion7();
        SearchListingsQuery variantA = new(
            Query: "أجهزة إلكترونية ذكية",
            CategoryId: categoryId,
            Brand: "أوربت",
            MinPriceMinor: 10_000,
            MaxPriceMinor: 500_000,
            MinRating: 4.0m,
            SortBy: "RELEVANCE",
            PageSize: 20);

        SearchListingsQuery variantB = new(
            Query: "  اجهزه   الكترونيه   ذكيه ",
            CategoryId: categoryId,
            Brand: "اوربت",
            MinPriceMinor: 10_000,
            MaxPriceMinor: 500_000,
            MinRating: 4.0m,
            SortBy: "relevance",
            PageSize: 20);

        Assert.Equal(variantA.CacheKey, variantB.CacheKey);
    }

    [Theory]
    [InlineData("relevance")]
    [InlineData("newest")]
    [InlineData("price_asc")]
    [InlineData("price_desc")]
    [InlineData("rating_desc")]
    public void ListingSearchCursor_RoundTripsForAllSortModes(string sortName)
    {
        Assert.True(ListingSearchCursor.TryParseSortBy(sortName, hasQuery: true, out ListingSortBy sortBy));
        Guid id = Guid.CreateVersion7();
        DateTimeOffset publishedAt = new(2026, 12, 1, 14, 30, 15, TimeSpan.Zero);

        ListingSearchCursor original = sortBy switch
        {
            ListingSortBy.Relevance => new ListingSearchCursor(sortBy, 1425L, null, null, id),
            ListingSortBy.Newest => new ListingSearchCursor(sortBy, null, null, publishedAt, id),
            ListingSortBy.PriceAsc => new ListingSearchCursor(sortBy, 199_900L, null, null, id),
            ListingSortBy.PriceDesc => new ListingSearchCursor(sortBy, 450_000L, null, null, id),
            ListingSortBy.RatingDesc => new ListingSearchCursor(sortBy, null, 4.75m, null, id),
            _ => throw new ArgumentOutOfRangeException(nameof(sortName))
        };

        string token = ListingSearchCursor.Encode(original);
        bool decoded = ListingSearchCursor.TryDecode(token, sortBy, out ListingSearchCursor? parsed);

        Assert.True(decoded);
        Assert.NotNull(parsed);
        Assert.Equal(original, parsed);
    }

    [Fact]
    public void ListingSearchCursor_RejectsSortMismatchAndMalformedTokens()
    {
        ListingSearchCursor priceCursor = new(ListingSortBy.PriceAsc, 15_000L, null, null, Guid.CreateVersion7());
        string token = ListingSearchCursor.Encode(priceCursor);

        Assert.False(ListingSearchCursor.TryDecode(token, ListingSortBy.PriceDesc, out _));
        Assert.False(ListingSearchCursor.TryDecode("not-a-valid-cursor!!!", ListingSortBy.Newest, out _));
        Assert.False(ListingSearchCursor.TryDecode(string.Empty, ListingSortBy.Newest, out _));
    }

    [Fact]
    public async Task Validator_RejectsInvalidPageSizePriceRangeRatingSortAndCursor()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        SearchListingsQueryValidator validator = new();

        SearchListingsQuery invalid = new(
            Query: new string('a', 201),
            Brand: new string('b', 121),
            MinPriceMinor: 50_000,
            MaxPriceMinor: 10_000,
            MinRating: 5.5m,
            SortBy: "unsupported_sort",
            Cursor: "tampered_cursor",
            PageSize: 101);

        ValidationResult result = await validator.ValidateAsync(invalid, ct);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorCode == "Catalog.Search.QueryTooLong");
        Assert.Contains(result.Errors, e => e.ErrorCode == "Catalog.Search.BrandTooLong");
        Assert.Contains(result.Errors, e => e.ErrorCode == "Catalog.Search.InvalidPriceRange");
        Assert.Contains(result.Errors, e => e.ErrorCode == "Catalog.Search.InvalidRatingFilter");
        Assert.Contains(result.Errors, e => e.ErrorCode == "Catalog.Search.InvalidSortBy");
        Assert.Contains(result.Errors, e => e.ErrorCode == "Catalog.Search.InvalidPageSize");
    }

    [Fact]
    public async Task Validator_RejectsCursorMismatchedWithEffectiveSort()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        SearchListingsQueryValidator validator = new();

        string newestCursor = ListingSearchCursor.Encode(
            new ListingSearchCursor(ListingSortBy.Newest, null, null, DateTimeOffset.UnixEpoch, Guid.CreateVersion7()));

        SearchListingsQuery query = new(
            Query: "هاتف",
            SortBy: null, // defaults to relevance when query is present
            Cursor: newestCursor,
            PageSize: 10);

        ValidationResult result = await validator.ValidateAsync(query, ct);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorCode == "Catalog.Search.InvalidCursor");
    }

    [Fact]
    public async Task Endpoint_GetListings_ReturnsProblemDetailsOnInvalidFilters_AndOkOnValidRequest()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using CatalogEndpointTestHost host = await CatalogEndpointTestHost.CreateAsync(cancellationToken: ct);

        Guid productId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid categoryId = Guid.CreateVersion7();

        host.ListingSearch.Seed(new ListingSearchRow(
            new ListingSummaryDto(
                productId,
                storeId,
                "Cairo Tech",
                "كايرو تك",
                categoryId,
                new LocalizedTextDto("شاشة أوربت ذكية", "Orbit Smart Display"),
                "orbit-smart-display",
                "Orbit",
                1_250_000,
                "EGP",
                4.80m,
                24,
                "catalog/img/display.webp",
                host.TimeProvider.GetUtcNow()),
            RelevanceScore: 1500,
            PriceSortValue: 1_250_000));

        using HttpResponseMessage badResponse = await host.Client.GetAsync(
            "/api/v1/catalog/listings?minPriceMinor=50000&maxPriceMinor=10000&pageSize=200",
            ct);
        Assert.Equal(HttpStatusCode.BadRequest, badResponse.StatusCode);

        using HttpResponseMessage okResponse = await host.Client.GetAsync(
            $"/api/v1/catalog/listings?q=%D8%B4%D8%A7%D8%B4%D9%87&categoryId={categoryId:D}&minPriceMinor=1000000&maxPriceMinor=2000000&minRating=4.5&pageSize=10",
            ct);
        Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);

        SearchListingsResponse? payload = await okResponse.Content.ReadFromJsonAsync<SearchListingsResponse>(WebJsonOptions, ct);
        Assert.NotNull(payload);
        Assert.Single(payload.Items);
        Assert.Equal(productId, payload.Items[0].ProductId);
        Assert.Equal("relevance", payload.AppliedSort);
        Assert.False(payload.HasMore);
        Assert.Null(payload.NextCursor);
    }
}
