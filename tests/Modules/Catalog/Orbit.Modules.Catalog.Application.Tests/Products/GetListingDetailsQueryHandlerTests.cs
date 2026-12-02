using FluentValidation.Results;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Caching;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories.GetCategoryTree;
using Orbit.Modules.Catalog.Application.Products.GetListingDetails;
using Orbit.Modules.Catalog.Application.Tests.TestDoubles;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Tests.Products;

public sealed class GetListingDetailsQueryHandlerTests
{
    [Fact]
    public async Task HandleAsync_ReturnsListingDetails_WhenPublishedListingExists()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid listingId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid categoryId = Guid.CreateVersion7();
        Guid variantId = Guid.CreateVersion7();
        DateTimeOffset publishedAt = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

        ListingDetailsDto expected = new(
            listingId,
            storeId,
            "Nile Electronics",
            "إلكترونيات النيل",
            categoryId,
            new LocalizedTextDto("هواتف ذكية", "Smartphones"),
            "smartphones",
            new LocalizedTextDto("هاتف أوربت برو", "Orbit Pro Phone"),
            new LocalizedTextDto("وصف عربي", "English description"),
            "orbit-pro-phone",
            "Orbit",
            MinPriceMinor: 1_250_000,
            Currency: "EGP",
            InStock: true,
            TotalAvailableQuantity: 15,
            RatingAverage: 4.80m,
            RatingCount: 24,
            PublishedAt: publishedAt,
            Attributes: new Dictionary<string, string>(StringComparer.Ordinal) { ["brand_origin"] = "Egypt" },
            Variants:
            [
                new ListingVariantDetailsDto(
                    variantId,
                    "SKU-ORB-1",
                    new LocalizedTextDto("أسود 128", "Black 128GB"),
                    new Dictionary<string, string>(StringComparer.Ordinal) { ["color"] = "black" },
                    DisplayPriceMinor: 1_250_000,
                    Currency: "EGP",
                    AvailableQuantity: 15,
                    InStock: true,
                    IsActive: true)
            ],
            Media:
            [
                new ProductMediaDto(
                    Guid.CreateVersion7(),
                    "catalog/products/orbit-pro/1.webp",
                    "image/webp",
                    "Front view",
                    DisplayOrder: 0,
                    IsPrimary: true)
            ]);

        StubListingDetailsReadRepository repository = new(expected);
        GetListingDetailsQueryHandler handler = new(
            repository,
            NullLogger<GetListingDetailsQueryHandler>.Instance);

        Result<GetListingDetailsResponse> result = await handler.HandleAsync(
            new GetListingDetailsQuery(listingId),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(listingId, result.Value.Listing.ListingId);
        Assert.Equal(1_250_000, result.Value.Listing.MinPriceMinor);
        Assert.True(result.Value.Listing.InStock);
        Assert.Equal(15, result.Value.Listing.TotalAvailableQuantity);
        Assert.Single(result.Value.Listing.Variants);
        Assert.Equal(1, repository.CallCount);
    }

    [Fact]
    public async Task HandleAsync_ReturnsNotFound_WhenListingIsMissingOrUnpublished()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StubListingDetailsReadRepository repository = new(listing: null);
        GetListingDetailsQueryHandler handler = new(
            repository,
            NullLogger<GetListingDetailsQueryHandler>.Instance);

        Result<GetListingDetailsResponse> result = await handler.HandleAsync(
            new GetListingDetailsQuery(Guid.CreateVersion7()),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.NotFound, result.Error.Type);
        Assert.Equal("Catalog.Listing.NotFound", result.Error.Code);
    }

    [Fact]
    public async Task Validator_RejectsEmptyListingId()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        GetListingDetailsQueryValidator validator = new();

        ValidationResult invalid = await validator.ValidateAsync(new GetListingDetailsQuery(Guid.Empty), ct);
        ValidationResult valid = await validator.ValidateAsync(new GetListingDetailsQuery(Guid.CreateVersion7()), ct);

        Assert.False(invalid.IsValid);
        Assert.True(valid.IsValid);
    }

    [Fact]
    public async Task CachingBehavior_CachesSuccessAndSkipsNotFound_ForGetListingDetailsAndGetCategoryTree()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid listingId = Guid.CreateVersion7();
        InMemoryQueryCache cache = new();

        ListingDetailsDto listing = new(
            listingId,
            Guid.CreateVersion7(),
            "Nile Electronics",
            null,
            Guid.CreateVersion7(),
            new LocalizedTextDto("إلكترونيات", "Electronics"),
            "electronics",
            new LocalizedTextDto("هاتف", "Phone"),
            null,
            "phone",
            "Orbit",
            MinPriceMinor: 500_000,
            Currency: "EGP",
            InStock: true,
            TotalAvailableQuantity: 4,
            RatingAverage: 4.5m,
            RatingCount: 2,
            PublishedAt: DateTimeOffset.UtcNow,
            Attributes: new Dictionary<string, string>(StringComparer.Ordinal),
            Variants: [],
            Media: []);

        StubListingDetailsReadRepository detailsRepo = new(listing);
        StubCategoryReadRepository categoryRepo = new();
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<IQueryCache>(cache);
        services.AddSingleton<IListingDetailsReadRepository>(detailsRepo);
        services.AddSingleton<Application.Abstractions.ICategoryReadRepository>(categoryRepo);
        services.AddOrbitDispatcher(opts =>
            opts.RegisterServicesFromAssemblyContaining<GetListingDetailsQuery>());

        await using ServiceProvider sp = services.BuildServiceProvider();
        IDispatcher dispatcher = sp.GetRequiredService<IDispatcher>();

        GetListingDetailsQuery detailsQuery = new(listingId);

        // First call populates cache; second call hits cache without touching repository.
        Result<GetListingDetailsResponse> first = await dispatcher.SendAsync(detailsQuery, ct);
        Result<GetListingDetailsResponse> second = await dispatcher.SendAsync(detailsQuery, ct);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(1, detailsRepo.CallCount);
        Assert.Equal($"catalog:listings:details:v1:{listingId:D}", detailsQuery.CacheKey);

        // Missing listing (404) must NOT be cached.
        GetListingDetailsQuery missingQuery = new(Guid.CreateVersion7());
        Result<GetListingDetailsResponse> miss1 = await dispatcher.SendAsync(missingQuery, ct);
        Result<GetListingDetailsResponse> miss2 = await dispatcher.SendAsync(missingQuery, ct);

        Assert.True(miss1.IsFailure);
        Assert.True(miss2.IsFailure);
        Assert.Equal(3, detailsRepo.CallCount);

        // GetCategoryTreeQuery implements ICacheableQuery with distinct keys for active vs all.
        GetCategoryTreeQuery activeTreeQuery = new(IncludeInactive: false);
        GetCategoryTreeQuery allTreeQuery = new(IncludeInactive: true);
        Assert.NotEqual(activeTreeQuery.CacheKey, allTreeQuery.CacheKey);
        Assert.True(activeTreeQuery.Expiration > TimeSpan.Zero);

        Result<GetCategoryTreeResponse> tree1 = await dispatcher.SendAsync(activeTreeQuery, ct);
        Result<GetCategoryTreeResponse> tree2 = await dispatcher.SendAsync(activeTreeQuery, ct);

        Assert.True(tree1.IsSuccess);
        Assert.True(tree2.IsSuccess);
        Assert.Equal(1, categoryRepo.CallCount);
    }

    private sealed class StubListingDetailsReadRepository(ListingDetailsDto? listing) : IListingDetailsReadRepository
    {
        public int CallCount { get; private set; }

        public Task<ListingDetailsDto?> GetByListingIdAsync(Guid listingId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            return Task.FromResult(listing is not null && listing.ListingId == listingId ? listing : null);
        }
    }

    private sealed class StubCategoryReadRepository : Application.Abstractions.ICategoryReadRepository
    {
        public int CallCount { get; private set; }

        public Task<IReadOnlyList<CategoryDto>> ListAllAsync(bool includeInactive, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            return Task.FromResult<IReadOnlyList<CategoryDto>>([]);
        }
    }

    private sealed class InMemoryQueryCache : IQueryCache
    {
        private readonly Dictionary<string, object> _entries = new(StringComparer.Ordinal);

        public Task<TResponse?> GetAsync<TResponse>(string key, CancellationToken cancellationToken)
            where TResponse : Result
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_entries.TryGetValue(key, out object? value) ? (TResponse)value : null);
        }

        public Task SetAsync<TResponse>(
            string key,
            TResponse response,
            TimeSpan? expiration,
            CancellationToken cancellationToken)
            where TResponse : Result
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (response.IsSuccess)
            {
                _entries[key] = response;
            }

            return Task.CompletedTask;
        }
    }
}
