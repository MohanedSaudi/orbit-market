using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Caching;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Catalog.Application.StoreCopies;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;
using Orbit.Modules.Catalog.Domain.StoreCopies;
using Orbit.Modules.Catalog.Infrastructure.Media;
using Orbit.Modules.Catalog.Presentation;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Application.Tests.TestDoubles;

internal sealed class FakeTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = initialUtcNow.ToUniversalTime();

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}

internal sealed record CapturedOutboxEvent(
    Guid EventId,
    string EventType,
    int Version,
    DateTimeOffset OccurredAt,
    string AggregateId,
    long AggregateVersion,
    object Payload);

internal sealed class InMemoryCatalogOutbox : ICatalogOutbox
{
    private readonly List<CapturedOutboxEvent> _events = [];

    public IReadOnlyList<CapturedOutboxEvent> Events => _events;

    public Task EnqueueAsync<TEvent>(
        Guid eventId,
        string eventType,
        int version,
        DateTimeOffset occurredAt,
        string aggregateId,
        long aggregateVersion,
        TEvent payload,
        CancellationToken cancellationToken)
        where TEvent : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        _events.Add(new CapturedOutboxEvent(
            eventId,
            eventType,
            version,
            occurredAt,
            aggregateId,
            aggregateVersion,
            payload));
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryCategoryRepository : ICategoryRepository, ICategoryReadRepository
{
    private readonly Dictionary<Guid, Category> _categories = [];

    public IReadOnlyCollection<Category> All => _categories.Values;

    public Task<Category?> GetByIdAsync(CategoryId id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_categories.GetValueOrDefault(id.Value));
    }

    public Task<bool> SlugExistsAsync(string slug, CategoryId? excludingId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool exists = _categories.Values.Any(c =>
            string.Equals(c.Slug, slug, StringComparison.OrdinalIgnoreCase) &&
            (excludingId is null || c.Id != excludingId));
        return Task.FromResult(exists);
    }

    public Task AddAsync(Category category, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _categories[category.Id.Value] = category;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<CategoryDto>> ListAllAsync(bool includeInactive, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<CategoryDto> items =
        [
            .. _categories.Values
                .Where(c => includeInactive || c.IsActive)
                .OrderBy(c => c.Slug, StringComparer.Ordinal)
                .Select(ToDto),
        ];
        return Task.FromResult(items);
    }

    private static CategoryDto ToDto(Category category) =>
        new(
            category.Id.Value,
            new LocalizedTextDto(category.Name.Ar, category.Name.En),
            category.Slug,
            category.ParentId?.Value,
            category.IsActive,
            new AttributeTemplateDto(
            [
                .. category.AttributeTemplate.Definitions.Select(d => new AttributeDefinitionDto(
                    d.Key,
                    new LocalizedTextDto(d.Label.Ar, d.Label.En),
                    d.DataType.ToString(),
                    d.IsRequired,
                    [.. d.AllowedValues])),
            ]));
}

internal sealed class InMemoryProductRepository : IProductRepository, IProductReadRepository
{
    private readonly Dictionary<Guid, Product> _products = [];

    public IReadOnlyCollection<Product> All => _products.Values;

    public Task<Product?> GetByIdAsync(ProductId id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_products.GetValueOrDefault(id.Value));
    }

    public Task<bool> SlugExistsForStoreAsync(
        Guid storeId,
        string slug,
        ProductId? excludingId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool exists = _products.Values.Any(p =>
            p.StoreId == storeId &&
            string.Equals(p.Slug, slug, StringComparison.OrdinalIgnoreCase) &&
            (excludingId is null || p.Id != excludingId));
        return Task.FromResult(exists);
    }

    public Task AddAsync(Product product, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _products[product.Id.Value] = product;
        return Task.CompletedTask;
    }

    public Task<ProductSummaryDto?> GetByIdAsync(Guid productId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_products.TryGetValue(productId, out Product? product) ? ToSummaryDto(product) : null);
    }

    public Task<IReadOnlyList<VendorProductListItem>> ListByStoreAsync(
        Guid storeId,
        string? status,
        int limit,
        DateTimeOffset? cursorCreatedAt,
        Guid? cursorId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IEnumerable<Product> query = _products.Values
            .Where(p => p.StoreId == storeId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(p => string.Equals(p.Status.ToString(), status, StringComparison.OrdinalIgnoreCase));
        }

        query = query
            .OrderByDescending(p => p.CreatedAt)
            .ThenByDescending(p => p.Id.Value);

        if (cursorCreatedAt.HasValue && cursorId.HasValue)
        {
            query = query.Where(p =>
                p.CreatedAt < cursorCreatedAt.Value ||
                (p.CreatedAt == cursorCreatedAt.Value && p.Id.Value.CompareTo(cursorId.Value) < 0));
        }

        IReadOnlyList<VendorProductListItem> items =
        [
            .. query.Take(limit).Select(p => new VendorProductListItem(
                p.Id.Value,
                p.StoreId,
                p.CategoryId.Value,
                new LocalizedTextDto(p.Title.Ar, p.Title.En),
                p.Slug,
                p.Brand,
                p.Status.ToString(),
                p.Variants.Count,
                p.CreatedAt,
                p.UpdatedAt)),
        ];

        return Task.FromResult(items);
    }

    private static ProductSummaryDto ToSummaryDto(Product product) =>
        new(
            product.Id.Value,
            product.StoreId,
            product.CategoryId.Value,
            new LocalizedTextDto(product.Title.Ar, product.Title.En),
            product.Description is null ? null : new LocalizedTextDto(product.Description.Ar, product.Description.En),
            product.Slug,
            product.Brand,
            product.Status.ToString(),
            new Dictionary<string, string>(product.Attributes, StringComparer.Ordinal),
            [
                .. product.Variants.Select(v => new VariantSummaryDto(
                    v.Id.Value,
                    product.Id.Value,
                    product.StoreId,
                    v.Sku,
                    new LocalizedTextDto(v.Title.Ar, v.Title.En),
                    new Dictionary<string, string>(v.Attributes, StringComparer.Ordinal),
                    v.IsActive)),
            ],
            [
                .. product.Media.Select(m => new ProductMediaDto(
                    m.Id.Value,
                    m.StorageKey,
                    m.ContentType,
                    m.AltText,
                    m.DisplayOrder,
                    m.IsPrimary)),
            ]);
}

internal sealed class InMemoryStoreSummaryRepository : IStoreSummaryRepository, IStoreSummaryReadRepository
{
    private readonly Dictionary<Guid, StoreSummary> _summaries = [];

    public IReadOnlyCollection<StoreSummary> All => _summaries.Values;

    public Task<StoreSummary?> GetByIdAsync(StoreSummaryId id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_summaries.GetValueOrDefault(id.Value));
    }

    public Task AddAsync(StoreSummary summary, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _summaries[summary.Id.Value] = summary;
        return Task.CompletedTask;
    }

    public Task<StoreSummaryDto?> GetByIdAsync(Guid storeId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_summaries.TryGetValue(storeId, out StoreSummary? summary))
        {
            return Task.FromResult<StoreSummaryDto?>(null);
        }

        return Task.FromResult<StoreSummaryDto?>(new StoreSummaryDto(
            summary.Id.Value,
            summary.Name,
            summary.NameAr,
            summary.IsActive,
            summary.RefreshedAt));
    }
}

internal sealed class InMemoryBlobObjectStore : IBlobObjectStore
{
    private readonly Dictionary<string, (byte[] Bytes, string ContentType)> _objects = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, (byte[] Bytes, string ContentType)> Objects => _objects;

    public bool FailNextPut { get; set; }

    public Task PutAsync(
        string storageKey,
        ReadOnlyMemory<byte> content,
        string contentType,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (FailNextPut)
        {
            FailNextPut = false;
            throw new IOException("Simulated blob storage write failure.");
        }

        _objects[storageKey] = (content.ToArray(), contentType);
        return Task.CompletedTask;
    }
}

internal sealed class FakeVendorsApi : IVendorsApi
{
    private readonly Dictionary<Guid, bool> _storeActive = [];
    private readonly HashSet<(Guid StoreId, Guid UserId)> _memberships = [];

    public int IsStoreActiveCallCount { get; private set; }

    public int IsStoreMemberCallCount { get; private set; }

    public void SeedStore(Guid storeId, bool isActive, params Guid[] memberUserIds)
    {
        _storeActive[storeId] = isActive;
        foreach (Guid userId in memberUserIds)
        {
            _memberships.Add((storeId, userId));
        }
    }

    public void SetStoreActive(Guid storeId, bool isActive) =>
        _storeActive[storeId] = isActive;

    public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_storeActive.TryGetValue(storeId, out bool isActive))
        {
            return Task.FromResult<StoreDto?>(null);
        }

        return Task.FromResult<StoreDto?>(new StoreDto(
            storeId,
            Guid.Empty,
            "Test Store",
            "متجر تجريبي",
            isActive ? "Active" : "Suspended",
            null,
            null,
            null,
            null,
            DateTimeOffset.UnixEpoch));
    }

    public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IsStoreActiveCallCount++;
        return Task.FromResult(_storeActive.TryGetValue(storeId, out bool isActive) && isActive);
    }

    public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IsStoreMemberCallCount++;
        return Task.FromResult(_memberships.Contains((storeId, userId)));
    }
}

internal sealed class InMemoryCatalogUnitOfWork(
    InMemoryCategoryRepository categories,
    InMemoryProductRepository products,
    IDispatcher dispatcher) : ICatalogUnitOfWork
{
    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IUnitOfWorkTransaction>(new Transaction(categories, products, dispatcher));

    private sealed class Transaction(
        InMemoryCategoryRepository categories,
        InMemoryProductRepository products,
        IDispatcher dispatcher) : IUnitOfWorkTransaction
    {
        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            List<IDomainEvent> events = [];
            foreach (IHasDomainEvents aggregate in categories.All.Cast<IHasDomainEvents>().Concat(products.All))
            {
                if (aggregate.DomainEvents.Count == 0)
                {
                    continue;
                }

                events.AddRange(aggregate.DomainEvents);
                aggregate.ClearDomainEvents();
            }

            foreach (IDomainEvent domainEvent in events)
            {
                Type notificationType = typeof(DomainEventNotification<>).MakeGenericType(domainEvent.GetType());
                object notification = Activator.CreateInstance(notificationType, domainEvent)!;
                await dispatcher.PublishAsync(notification, cancellationToken).ConfigureAwait(false);
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal sealed class TestHeaderAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "TestHeader";
    public const string UserIdHeader = "X-Test-User-Id";
    public const string RolesHeader = "X-Test-Roles";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(UserIdHeader, out var userIds) || string.IsNullOrWhiteSpace(userIds))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        List<Claim> claims = [new Claim("sub", userIds.ToString())];
        if (Request.Headers.TryGetValue(RolesHeader, out var roles) && !string.IsNullOrWhiteSpace(roles))
        {
            foreach (string role in roles.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }
        }

        ClaimsIdentity identity = new(claims, SchemeName);
        AuthenticationTicket ticket = new(new ClaimsPrincipal(identity), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

internal sealed class InMemoryListingSearchReadRepository : IListingSearchReadRepository
{
    private readonly List<ListingSearchRow> _rows = [];

    public void Seed(ListingSearchRow row) => _rows.Add(row);

    public Task<IReadOnlyList<ListingSearchRow>> SearchAsync(
        ListingSearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IEnumerable<ListingSearchRow> query = _rows;

        if (!string.IsNullOrWhiteSpace(criteria.NormalizedQuery))
        {
            query = query.Where(r =>
                ArabicTextNormalizer.Normalize(r.Listing.Title.Ar).Contains(criteria.NormalizedQuery, StringComparison.Ordinal) ||
                r.Listing.Title.En.Contains(criteria.LowerQuery ?? string.Empty, StringComparison.OrdinalIgnoreCase));
        }

        if (criteria.CategoryId.HasValue)
        {
            query = query.Where(r => r.Listing.CategoryId == criteria.CategoryId.Value);
        }

        if (!string.IsNullOrWhiteSpace(criteria.NormalizedBrand))
        {
            query = query.Where(r =>
                string.Equals(ArabicTextNormalizer.Normalize(r.Listing.Brand), criteria.NormalizedBrand, StringComparison.Ordinal));
        }

        if (criteria.MinPriceMinor.HasValue)
        {
            query = query.Where(r => r.Listing.MinPriceMinor.HasValue && r.Listing.MinPriceMinor.Value >= criteria.MinPriceMinor.Value);
        }

        if (criteria.MaxPriceMinor.HasValue)
        {
            query = query.Where(r => r.Listing.MinPriceMinor.HasValue && r.Listing.MinPriceMinor.Value <= criteria.MaxPriceMinor.Value);
        }

        if (criteria.MinRating.HasValue)
        {
            query = query.Where(r => r.Listing.RatingAverage >= criteria.MinRating.Value);
        }

        return Task.FromResult<IReadOnlyList<ListingSearchRow>>([.. query.Take(criteria.Limit)]);
    }
}

internal sealed class InMemoryNoOpQueryCache : IQueryCache
{
    public Task<TResponse?> GetAsync<TResponse>(string key, CancellationToken cancellationToken)
        where TResponse : Result
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<TResponse?>(null);
    }

    public Task SetAsync<TResponse>(
        string key,
        TResponse response,
        TimeSpan? expiration,
        CancellationToken cancellationToken)
        where TResponse : Result
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryNoOpListingCacheInvalidator : IListingCacheInvalidator
{
    public Task<long> InvalidateTagsAsync(IReadOnlyCollection<string> tags, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(0L);
    }

    public Task<long> InvalidateProductAsync(
        Guid productId,
        Guid storeId,
        Guid? categoryId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(0L);
    }
}

internal sealed class CatalogEndpointTestHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private CatalogEndpointTestHost(
        WebApplication app,
        FakeTimeProvider timeProvider,
        InMemoryCategoryRepository categories,
        InMemoryProductRepository products,
        InMemoryListingSearchReadRepository listingSearch,
        InMemoryCatalogOutbox outbox,
        FakeVendorsApi vendorsApi)
    {
        _app = app;
        TimeProvider = timeProvider;
        Categories = categories;
        Products = products;
        ListingSearch = listingSearch;
        Outbox = outbox;
        VendorsApi = vendorsApi;
        Client = app.GetTestClient();
    }

    public FakeTimeProvider TimeProvider { get; }

    public InMemoryCategoryRepository Categories { get; }

    public InMemoryProductRepository Products { get; }

    public InMemoryListingSearchReadRepository ListingSearch { get; }

    public InMemoryCatalogOutbox Outbox { get; }

    public FakeVendorsApi VendorsApi { get; }

    public HttpClient Client { get; }

    public static async Task<CatalogEndpointTestHost> CreateAsync(
        DateTimeOffset? initialUtcNow = null,
        CancellationToken cancellationToken = default)
    {
        FakeTimeProvider timeProvider = new(initialUtcNow ?? new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        InMemoryCategoryRepository categories = new();
        InMemoryProductRepository products = new();
        InMemoryListingSearchReadRepository listingSearch = new();
        InMemoryCatalogOutbox outbox = new();
        FakeVendorsApi vendorsApi = new();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        builder.Services.AddSingleton<TimeProvider>(timeProvider);
        builder.Services.AddSingleton(categories);
        builder.Services.AddSingleton<ICategoryRepository>(categories);
        builder.Services.AddSingleton<ICategoryReadRepository>(categories);
        builder.Services.AddSingleton(products);
        builder.Services.AddSingleton<IProductRepository>(products);
        builder.Services.AddSingleton<IProductReadRepository>(products);
        builder.Services.AddSingleton(listingSearch);
        builder.Services.AddSingleton<IListingSearchReadRepository>(listingSearch);
        builder.Services.AddSingleton<IQueryCache, InMemoryNoOpQueryCache>();
        builder.Services.AddSingleton<IListingCacheInvalidator, InMemoryNoOpListingCacheInvalidator>();
        builder.Services.AddSingleton<ICatalogOutbox>(outbox);
        builder.Services.AddSingleton<IVendorsApi>(vendorsApi);
        builder.Services.AddScoped<InMemoryCatalogUnitOfWork>();
        builder.Services.AddScoped<ICatalogUnitOfWork>(sp => sp.GetRequiredService<InMemoryCatalogUnitOfWork>());
        builder.Services.AddModuleUnitOfWork<ICatalogUnitOfWork, ICatalogUnitOfWork>();

        builder.Services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<ICatalogUnitOfWork>());

        builder.Services.AddAuthentication(TestHeaderAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>(TestHeaderAuthHandler.SchemeName, _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddCatalogAuthorization();

        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapCatalogEndpoints();

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        return new CatalogEndpointTestHost(app, timeProvider, categories, products, listingSearch, outbox, vendorsApi);
    }

    public static HttpRequestMessage CreateRequest(
        HttpMethod method,
        string path,
        Guid? userId = null,
        object? body = null,
        string? roles = null)
    {
        HttpRequestMessage message = new(method, path);
        if (userId.HasValue)
        {
            message.Headers.Add(TestHeaderAuthHandler.UserIdHeader, userId.Value.ToString("D"));
        }

        if (!string.IsNullOrWhiteSpace(roles))
        {
            message.Headers.Add(TestHeaderAuthHandler.RolesHeader, roles);
        }

        if (body is not null)
        {
            message.Content = JsonContent.Create(body);
        }

        return message;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }
}
