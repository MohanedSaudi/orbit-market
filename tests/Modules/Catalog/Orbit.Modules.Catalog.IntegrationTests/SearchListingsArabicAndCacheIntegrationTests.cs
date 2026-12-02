using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Dapper;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Infrastructure;
using Orbit.Modules.Catalog.Infrastructure.Persistence;
using Orbit.Modules.Catalog.IntegrationTests.Fixtures;

namespace Orbit.Modules.Catalog.IntegrationTests;

[Collection(CatalogIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class SearchListingsArabicAndCacheIntegrationTests(CatalogIntegrationFixture fixture)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task SearchListings_MatchesArabicVariants_AppliesFacets_PaginatesWithoutDuplicates_AndInvalidatesRedisTagCache()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        Guid ownerUserId = Guid.CreateVersion7();
        Guid adminUserId = Guid.CreateVersion7();
        Guid moderatorUserId = Guid.CreateVersion7();

        Guid storeId = await fixture.CreateApprovedStoreAsync(ownerUserId, adminUserId, "Nile Electronics", ct);
        await fixture.FlushVendorsOutboxAsync(ct);

        CategoryDto parentCategory = await fixture.CreateCategoryAsync(
            adminUserId,
            $"elec-parent-{Guid.NewGuid():N}",
            ct);

        CategoryDto childCategory = await fixture.CreateCategoryAsync(
            adminUserId,
            $"elec-child-{Guid.NewGuid():N}",
            ct,
            parentId: parentCategory.Id);

        // Seed 6 published bilingual listings with Arabic hamza/teh-marbuta/alef-maksura/diacritics variants
        // plus 1 draft (unpublished) product that must never appear in search results.
        List<(ProductSummaryDto Product, long PriceMinor, decimal Rating)> seeded = [];

        (string TitleAr, string TitleEn, string DescAr, string DescEn, string Brand, long Price, decimal Rating, int RatingCount)[] specs =
        [
            ("أجهزة إلكترونية: شاشة ذكية أولى", "Smart Display Alpha", "شاشة ألترا عالية الدقة", "Ultra HD display", "أوربت", 1_500_000, 4.90m, 42),
            ("اجهزه الكترونيه: شاشه ذكيه ثانيه", "Smart Display Beta", "شاشه متطورة للألعاب", "Advanced gaming display", "اوربت", 1_200_000, 4.70m, 31),
            ("أَجْهِزَةٌ إِلِكْتُرُونِيَّةٌ: شَاشَةٌ ثَالِثَةٌ", "Smart Display Gamma", "مقهى رقمي وشاشة عرض", "Digital cafe display", "أوربت", 1_800_000, 4.60m, 19),
            ("اجهزه الكترونيه: شاشه رابعه للمقهي", "Smart Display Delta", "مقهي وعرض احترافي", "Pro cafe screen", "اوربت", 1_400_000, 4.50m, 15),
            ("أجهزة إلكترونية: شاشة خامسة اقتصادية", "Budget Display Epsilon", "شاشة اقتصادية للمنزل", "Budget home display", "أوربت", 950_000, 4.20m, 11),
            ("أجهزة إلكترونية: ثلاجة فاخرة", "Luxury Fridge Zeta", "ثلاجة منزلية موفرة", "Energy saving fridge", "سامسونج", 3_500_000, 3.80m, 7)
        ];

        for (int i = 0; i < specs.Length; i++)
        {
            var spec = specs[i];
            ProductSummaryDto published = await fixture.CreateSubmitAndApproveCustomProductAsync(
                storeId,
                ownerUserId,
                moderatorUserId,
                childCategory.Id,
                spec.TitleAr,
                spec.TitleEn,
                spec.DescAr,
                spec.DescEn,
                spec.Brand,
                $"search-prod-{i}-{Guid.NewGuid():N}",
                $"SKU-S{i}-{Guid.NewGuid():N}"[..16],
                ct);

            await fixture.SetListingFacetMetadataAsync(
                published.ProductId,
                spec.Price,
                "EGP",
                spec.Rating,
                spec.RatingCount,
                ct);

            seeded.Add((published, spec.Price, spec.Rating));
        }

        // Draft product with matching title must NOT be returned.
        ProductSummaryDto draftOnly = await fixture.CreateDraftCustomProductAsync(
            storeId,
            ownerUserId,
            childCategory.Id,
            "أجهزة إلكترونية: شاشة مسودة",
            "Draft Smart Display",
            "مسودة غير منشورة",
            "Unpublished draft",
            "أوربت",
            $"draft-prod-{Guid.NewGuid():N}",
            $"SKU-DR-{Guid.NewGuid():N}"[..16],
            ct);
        await fixture.SetListingFacetMetadataAsync(draftOnly.ProductId, 1_300_000, "EGP", 5.00m, 10, ct);

        using HttpClient publicClient = fixture.CreateAnonymousClient();

        // 1. Arabic spelling variants (أ/إ/آ -> ا, ة -> ه, diacritics stripped) + parent category traversal + price/brand/rating filters
        string arabicQuery = Uri.EscapeDataString("اجهزه الكترونيه شاشه");
        string brandFilter = Uri.EscapeDataString("اوربت");
        string baseUrl =
            $"/api/v1/catalog/listings?q={arabicQuery}&categoryId={parentCategory.Id:D}&brand={brandFilter}&minPriceMinor=1000000&maxPriceMinor=2000000&minRating=4.5";

        // 2. Keyset pagination across multiple pages with pageSize=2 (4 matching items -> 2 full pages, 0 duplicates)
        HashSet<Guid> collectedIds = [];
        string? cursor = null;
        int pageCount = 0;
        do
        {
            string url = cursor is null
                ? $"{baseUrl}&sortBy=price_asc&pageSize=2"
                : $"{baseUrl}&sortBy=price_asc&pageSize=2&cursor={Uri.EscapeDataString(cursor)}";

            using HttpResponseMessage response = await publicClient.GetAsync(url, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            SearchListingsResponse? page = await response.Content.ReadFromJsonAsync<SearchListingsResponse>(WebJsonOptions, ct);
            Assert.NotNull(page);
            Assert.Equal("price_asc", page.AppliedSort);

            foreach (ListingSummaryDto item in page.Items)
            {
                Assert.True(collectedIds.Add(item.ProductId), $"Duplicate product '{item.ProductId}' returned across keyset pages.");
                Assert.NotEqual(draftOnly.ProductId, item.ProductId);
                Assert.InRange(item.MinPriceMinor ?? 0, 1_000_000, 2_000_000);
                Assert.True(item.RatingAverage >= 4.5m);
            }

            cursor = page.NextCursor;
            pageCount++;
            Assert.True(pageCount <= 5, "Unexpected infinite keyset pagination loop.");
        }
        while (cursor is not null);

        Assert.Equal(4, collectedIds.Count);
        Assert.Contains(seeded[0].Product.ProductId, collectedIds);
        Assert.Contains(seeded[1].Product.ProductId, collectedIds);
        Assert.Contains(seeded[2].Product.ProductId, collectedIds);
        Assert.Contains(seeded[3].Product.ProductId, collectedIds);
        Assert.DoesNotContain(seeded[4].Product.ProductId, collectedIds); // filtered out by price < 1_000_000 and rating < 4.5
        Assert.DoesNotContain(seeded[5].Product.ProductId, collectedIds); // filtered out by brand/price/rating

        // Also verify Alef Maksura (ى -> ي) variant matching: search "مقهى" finds both "مقهى" and "مقهي"
        string cafeUrl = $"/api/v1/catalog/listings?q={Uri.EscapeDataString("مقهى")}&categoryId={parentCategory.Id:D}&pageSize=10";
        using HttpResponseMessage cafeResp = await publicClient.GetAsync(cafeUrl, ct);
        Assert.Equal(HttpStatusCode.OK, cafeResp.StatusCode);
        SearchListingsResponse? cafePage = await cafeResp.Content.ReadFromJsonAsync<SearchListingsResponse>(WebJsonOptions, ct);
        Assert.NotNull(cafePage);
        Assert.Contains(cafePage.Items, x => x.ProductId == seeded[2].Product.ProductId);
        Assert.Contains(cafePage.Items, x => x.ProductId == seeded[3].Product.ProductId);

        // 3. Relevance keyset pagination stability (zero duplicates across pages)
        HashSet<Guid> relevanceIds = [];
        string? relCursor = null;
        do
        {
            string url = relCursor is null
                ? $"{baseUrl}&sortBy=relevance&pageSize=2"
                : $"{baseUrl}&sortBy=relevance&pageSize=2&cursor={Uri.EscapeDataString(relCursor)}";
            using HttpResponseMessage relResp = await publicClient.GetAsync(url, ct);
            Assert.Equal(HttpStatusCode.OK, relResp.StatusCode);
            SearchListingsResponse? page = await relResp.Content.ReadFromJsonAsync<SearchListingsResponse>(WebJsonOptions, ct);
            Assert.NotNull(page);
            foreach (ListingSummaryDto item in page.Items)
            {
                Assert.True(relevanceIds.Add(item.ProductId));
            }

            relCursor = page.NextCursor;
        }
        while (relCursor is not null);
        Assert.Equal(4, relevanceIds.Count);

        // 4. Latency sanity check (<150ms p95 across 10 indexed queries)
        List<double> latenciesMs = [];
        for (int run = 0; run < 10; run++)
        {
            string freshUrl =
                $"/api/v1/catalog/listings?q={arabicQuery}&categoryId={parentCategory.Id:D}&brand={brandFilter}&minPriceMinor={1_000_000 + run}&maxPriceMinor=2000000&minRating=4.5&sortBy=rating_desc&pageSize=20";
            Stopwatch sw = Stopwatch.StartNew();
            using HttpResponseMessage latencyResp = await publicClient.GetAsync(freshUrl, ct);
            sw.Stop();
            Assert.Equal(HttpStatusCode.OK, latencyResp.StatusCode);
            latenciesMs.Add(sw.Elapsed.TotalMilliseconds);
        }

        latenciesMs.Sort();
        double p95Ms = latenciesMs[(int)Math.Ceiling(latenciesMs.Count * 0.95) - 1];
        Assert.True(p95Ms < 150.0, $"Expected SearchListings p95 < 150ms, observed {p95Ms:F2}ms.");

        // 5. Redis tag cache hit + tag purge invalidation
        Guid targetProductId = seeded[1].Product.ProductId;
        string cacheProbeUrl = $"{baseUrl}&sortBy=price_asc&pageSize=10";

        // Warm cache
        using HttpResponseMessage warmResp = await publicClient.GetAsync(cacheProbeUrl, ct);
        Assert.Equal(HttpStatusCode.OK, warmResp.StatusCode);
        SearchListingsResponse? warmPage = await warmResp.Content.ReadFromJsonAsync<SearchListingsResponse>(WebJsonOptions, ct);
        Assert.NotNull(warmPage);
        Assert.Equal(1_200_000, warmPage.Items.Single(x => x.ProductId == targetProductId).MinPriceMinor);

        // Mutate price directly in PostgreSQL behind Redis cache — cached response MUST still return old price (1_200_000)
        await fixture.SetListingFacetMetadataAsync(targetProductId, 1_234_500, "EGP", 4.70m, 31, ct);

        using HttpResponseMessage cachedResp = await publicClient.GetAsync(cacheProbeUrl, ct);
        Assert.Equal(HttpStatusCode.OK, cachedResp.StatusCode);
        SearchListingsResponse? cachedPage = await cachedResp.Content.ReadFromJsonAsync<SearchListingsResponse>(WebJsonOptions, ct);
        Assert.NotNull(cachedPage);
        Assert.Equal(1_200_000, cachedPage.Items.Single(x => x.ProductId == targetProductId).MinPriceMinor);

        // Purge by category tag via IListingCacheInvalidator — next request MUST observe fresh DB price (1_234_500)
        IListingCacheInvalidator invalidator = fixture.Services.GetRequiredService<IListingCacheInvalidator>();
        long purgedKeys = await invalidator.InvalidateTagsAsync([ListingCacheTags.ForCategory(childCategory.Id)], ct);
        Assert.True(purgedKeys >= 1, "Expected at least one cached search entry to be purged by category tag.");

        using HttpResponseMessage refreshedResp = await publicClient.GetAsync(cacheProbeUrl, ct);
        Assert.Equal(HttpStatusCode.OK, refreshedResp.StatusCode);
        SearchListingsResponse? refreshedPage = await refreshedResp.Content.ReadFromJsonAsync<SearchListingsResponse>(WebJsonOptions, ct);
        Assert.NotNull(refreshedPage);
        Assert.Equal(1_234_500, refreshedPage.Items.Single(x => x.ProductId == targetProductId).MinPriceMinor);
    }

    [Fact]
    public async Task SearchListings_ExecutesUnderLeastPrivilegeCatalogRole_WithPgTrgmAndNormalizeArabic()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string catalogRole = "orbit_catalog_search_role";
        const string catalogPass = "catalog_search_pass_2026";

        await using NpgsqlConnection adminConn = await fixture.OpenDbConnectionAsync(ct);
        await ModuleRoleProvisioner.ProvisionAsync(
            adminConn,
            new ModuleDatabaseProvisioningSpec(CatalogModule.SchemaName, catalogRole, catalogPass, GrantCreateOnSchema: false),
            ct);

        string roleConnString = fixture.BuildRoleConnectionString(catalogRole, catalogPass);
        await using NpgsqlDataSource roleDataSource = NpgsqlDataSource.Create(roleConnString);
        await using NpgsqlConnectionFactory roleFactory = new(roleDataSource);

        DapperListingSearchReadRepository repo = new(roleFactory);
        string normalized = ArabicTextNormalizer.Normalize("أجهزة شاشة");
        ListingSearchCriteria criteria = new(
            RawQuery: "أجهزة شاشة",
            NormalizedQuery: normalized,
            LowerQuery: normalized,
            NormalizedLikePattern: ArabicTextNormalizer.EscapeLikePattern(normalized),
            LowerLikePattern: ArabicTextNormalizer.EscapeLikePattern(normalized),
            CategoryId: null,
            NormalizedBrand: null,
            MinPriceMinor: null,
            MaxPriceMinor: null,
            MinRating: null,
            SortBy: ListingSortBy.Relevance,
            Cursor: null,
            Limit: 10);

        IReadOnlyList<ListingSearchRow> rows = await repo.SearchAsync(criteria, ct);
        Assert.NotNull(rows);

        // Verify direct call to normalize_arabic and pg_trgm similarity succeeds under the catalog role
        await using var roleConn = await roleFactory.OpenReadConnectionAsync(ct);
        string dbNormalized = await roleConn.QuerySingleAsync<string>(
            new CommandDefinition(
                """SELECT "catalog".normalize_arabic(@Text);""",
                new { Text = "أَجْهِزَةٌ ذَكِيَّةٌ" },
                cancellationToken: ct));
        Assert.Equal("اجهزه ذكيه", dbNormalized);
    }
}
