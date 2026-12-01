using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.PriceLists.Events;
using Orbit.Modules.Pricing.Infrastructure;
using Orbit.Modules.Pricing.Infrastructure.Messaging;
using Orbit.Modules.Pricing.Infrastructure.Persistence;
using Orbit.Modules.Pricing.Presentation;

namespace Orbit.Modules.Pricing.Application.Tests;

public sealed class ModuleWiringTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AddPricingModule_RegistersCoreServicesConsumersAndEventTypes()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddPricingModule("Host=localhost;Port=5432;Database=orbit_test;Username=orbit_pricing");

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPricingApi>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPriceListRepository>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPricingUnitOfWork>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPricingOutbox>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<ProductPublishedIntegrationEvent>>());

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterPricingIntegrationEvents();

        Assert.True(registry.TryResolve(PricingEventTypes.PriceChanged, 1, out Type? priceChangedType));
        Assert.Equal(typeof(PriceChangedIntegrationEvent), priceChangedType);
        Assert.True(registry.TryResolve(CatalogEventTypes.ProductPublished, 1, out Type? publishedType));
        Assert.Equal(typeof(ProductPublishedIntegrationEvent), publishedType);
    }

    [Fact]
    public void PricingOutboxEventMapper_MapsPriceChangedDomainEventToStableContract()
    {
        FakeTimeProvider clock = new(BaseTime);
        PricingOutboxEventMapper mapper = new();
        PriceChangedDomainEvent domainEvent = new(
            PriceListId.New(clock),
            PriceEntryId.New(clock),
            Guid.CreateVersion7(BaseTime),
            SkuId.From(Guid.CreateVersion7(BaseTime)),
            Money.FromMinorUnits(10000, Currency.Egp).Value,
            Money.FromMinorUnits(11400, Currency.Egp).Value,
            clock);

        OutboxEventDescriptor? descriptor = mapper.Map(domainEvent);

        Assert.NotNull(descriptor);
        Assert.Equal(PricingEventTypes.PriceChanged, descriptor.EventType);
        PriceChangedIntegrationEvent payload = Assert.IsType<PriceChangedIntegrationEvent>(descriptor.Payload);
        Assert.Equal(10000, payload.PreviousUnitPriceMinorUnits);
        Assert.Equal(11400, payload.NewUnitPriceMinorUnits);
        Assert.Equal("EGP", payload.CurrencyCode);
    }

    [Fact]
    public void MapPricingEndpoints_RegistersAuthorizedPriceRoutes()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddPricingModule("Host=localhost;Port=5432;Database=orbit_test;Username=orbit_pricing");
        using WebApplication app = builder.Build();

        app.MapPricingEndpoints();

        IEndpointRouteBuilder routeBuilder = app;
        RouteEndpoint[] endpoints =
        [
            .. routeBuilder.DataSources
                .SelectMany(static ds => ds.Endpoints)
                .OfType<RouteEndpoint>(),
        ];

        Assert.Equal(2, endpoints.Length);
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/v1/pricing/skus/{skuId:guid}/price");
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/v1/pricing/skus/{skuId:guid}");
        Assert.All(endpoints, e =>
            Assert.NotNull(e.Metadata.GetMetadata<IAuthorizeData>()));
    }

    [Fact]
    public void PricingDbContext_BuildsModelInPricingSchemaWithXminConcurrency()
    {
        PricingDbContextFactory factory = new();
        using PricingDbContext dbContext = factory.CreateDbContext([]);

        Assert.Equal("pricing", dbContext.Model.GetDefaultSchema());
        IEntityType? priceListEntity = dbContext.Model.FindEntityType(typeof(PriceList));
        IEntityType? priceEntryEntity = dbContext.Model.FindEntityType(typeof(PriceEntry));

        Assert.NotNull(priceListEntity);
        Assert.NotNull(priceEntryEntity);
        Assert.Equal("price_lists", priceListEntity.GetTableName());
        Assert.Equal("price_entries", priceEntryEntity.GetTableName());
        Assert.NotNull(priceListEntity.FindProperty("xmin"));
    }
}
