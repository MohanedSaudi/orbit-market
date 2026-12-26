using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Npgsql;

using Orbit.BuildingBlocks.Application.Caching;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Application.IntegrationEventHandlers;
using Orbit.Modules.Catalog.Application.Products.GetListingDetails;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Catalog.Application.StoreCopies;
using Orbit.Modules.Catalog.Contracts;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;
using Orbit.Modules.Catalog.Domain.StoreCopies;
using Orbit.Modules.Catalog.Infrastructure.Caching;
using Orbit.Modules.Catalog.Infrastructure.Categories;
using Orbit.Modules.Catalog.Infrastructure.Gateways;
using Orbit.Modules.Catalog.Infrastructure.Messaging;
using Orbit.Modules.Catalog.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Infrastructure.Products;
using Orbit.Modules.Catalog.Infrastructure.PublicApi;
using Orbit.Modules.Catalog.Infrastructure.StoreCopies;

using StackExchange.Redis;

namespace Orbit.Modules.Catalog.Infrastructure;

public static class CatalogModule
{
    public const string ModuleName = "catalog";
    public const string SchemaName = CatalogDbContext.SchemaName;

    public static IServiceCollection AddCatalogModule(
        this IServiceCollection services,
        string connectionString,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);

        services.AddDbContext<CatalogDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", CatalogDbContext.SchemaName)));

        services.TryAddSingleton<IDbConnectionFactory>(_ =>
            new NpgsqlConnectionFactory(NpgsqlDataSource.Create(connectionString), ownsDataSources: true));

        services.AddScoped<CatalogUnitOfWork>();
        services.AddScoped<ICatalogUnitOfWork>(sp => sp.GetRequiredService<CatalogUnitOfWork>());
        services.AddModuleUnitOfWork<ICatalogUnitOfWork, ICatalogUnitOfWork>();

        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<ICategoryReadRepository, DapperCategoryReadRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IProductReadRepository, DapperProductReadRepository>();
        services.AddScoped<IListingDetailsReadRepository, DapperListingDetailsReadRepository>();
        services.AddScoped<IListingReadCopyRepository, DapperListingReadCopyRepository>();
        services.AddScoped<IListingSearchReadRepository, DapperListingSearchReadRepository>();
        CatalogAdsGatewayOptions adsGatewayOptions = new();
        configuration?.GetSection(CatalogAdsGatewayOptions.SectionName).Bind(adsGatewayOptions);
        services.TryAddSingleton(adsGatewayOptions);
        services.TryAddSingleton<AdsGatewayResiliencePolicy>();
        services.AddScoped<IAdsSponsoredSlotsGateway, AdsGateway>();
        services.AddScoped<IStoreSummaryRepository, StoreSummaryRepository>();
        services.AddScoped<IStoreSummaryReadRepository, DapperStoreSummaryReadRepository>();
        services.AddScoped<ICatalogOutbox, CatalogOutbox>();
        services.AddScoped<ICatalogApi, CatalogApi>();

        string? redisConnectionString = configuration?.GetConnectionString("redis");
        if (!string.IsNullOrWhiteSpace(redisConnectionString))
        {
            services.TryAddSingleton<IConnectionMultiplexer>(_ =>
            {
                ConfigurationOptions redisConfig = ConfigurationOptions.Parse(redisConnectionString);
                redisConfig.AbortOnConnectFail = false;
                return ConnectionMultiplexer.Connect(redisConfig);
            });
        }

        services.TryAddSingleton<IQueryCache>(sp =>
        {
            IConnectionMultiplexer? redis = sp.GetService<IConnectionMultiplexer>();
            return redis is null
                ? new NoOpQueryCache()
                : new ListingCache(redis, sp.GetRequiredService<ILogger<ListingCache>>());
        });

        services.TryAddSingleton<IListingCacheInvalidator>(sp =>
        {
            IConnectionMultiplexer? redis = sp.GetService<IConnectionMultiplexer>();
            return redis is null
                ? new NoOpListingCacheInvalidator()
                : new CacheTagInvalidator(redis, sp.GetRequiredService<ILogger<CacheTagInvalidator>>());
        });

        services.AddCatalogConsumers();

        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<ICatalogUnitOfWork>());

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterCatalogIntegrationEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<ProductSubmittedIntegrationEvent>(CatalogEventTypes.ProductSubmitted, version: 1);
        registry.Register<ProductRejectedIntegrationEvent>(CatalogEventTypes.ProductRejected, version: 1);
        registry.Register<ProductPublishedIntegrationEvent>(CatalogEventTypes.ProductPublished, version: 1);
        registry.Register<ProductUnpublishedIntegrationEvent>(CatalogEventTypes.ProductUnpublished, version: 1);
        registry.Register<ProductChangedIntegrationEvent>(CatalogEventTypes.ProductChanged, version: 1);
        registry.RegisterCatalogConsumedEvents();

        return registry;
    }
}
