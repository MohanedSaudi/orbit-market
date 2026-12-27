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
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Coupons.Events;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.PriceLists.Events;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Pricing.Domain.Promotions.Events;
using Orbit.Modules.Pricing.Infrastructure;
using Orbit.Modules.Pricing.Infrastructure.Jobs;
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
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ICouponRepository>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPromotionRepository>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPricingReadStore>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ExpirePromotionsJob>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAtomicCouponCounter>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPricingUnitOfWork>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPricingOutbox>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<ProductPublishedIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<OrderCancelledIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<OrderGroupRejectedIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<PaymentFailedIntegrationEvent>>());

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterPricingIntegrationEvents();

        Assert.True(registry.TryResolve(PricingEventTypes.PriceChanged, 1, out Type? priceChangedType));
        Assert.Equal(typeof(PriceChangedIntegrationEvent), priceChangedType);
        Assert.True(registry.TryResolve(PricingEventTypes.CouponRedeemed, 1, out Type? couponRedeemedType));
        Assert.Equal(typeof(CouponRedeemedIntegrationEvent), couponRedeemedType);
        Assert.True(registry.TryResolve(PricingEventTypes.CouponRedemptionReverted, 1, out Type? couponRevertedType));
        Assert.Equal(typeof(CouponRedemptionRevertedIntegrationEvent), couponRevertedType);
        Assert.True(registry.TryResolve(PricingEventTypes.CouponExhausted, 1, out Type? couponExhaustedType));
        Assert.Equal(typeof(CouponExhaustedIntegrationEvent), couponExhaustedType);
        Assert.True(registry.TryResolve(PricingEventTypes.PromotionExpired, 1, out Type? promotionExpiredType));
        Assert.Equal(typeof(PromotionExpiredIntegrationEvent), promotionExpiredType);
        Assert.True(registry.TryResolve(PricingEventTypes.PromotionBudgetExhausted, 1, out Type? promotionBudgetExhaustedType));
        Assert.Equal(typeof(PromotionBudgetExhaustedIntegrationEvent), promotionBudgetExhaustedType);
        Assert.True(registry.TryResolve(CatalogEventTypes.ProductPublished, 1, out Type? publishedType));
        Assert.Equal(typeof(ProductPublishedIntegrationEvent), publishedType);
        Assert.True(registry.TryResolve(OrderingEventTypes.OrderGroupPlaced, 1, out Type? placedType));
        Assert.Equal(typeof(OrderGroupPlacedIntegrationEvent), placedType);
        Assert.True(registry.TryResolve(OrderingEventTypes.OrderCancelled, 1, out Type? cancelledType));
        Assert.Equal(typeof(OrderCancelledIntegrationEvent), cancelledType);
        Assert.True(registry.TryResolve(OrderingEventTypes.OrderGroupRejected, 1, out Type? rejectedType));
        Assert.Equal(typeof(OrderGroupRejectedIntegrationEvent), rejectedType);
        Assert.True(registry.TryResolve(PaymentsEventTypes.PaymentFailed, 1, out Type? paymentFailedType));
        Assert.Equal(typeof(PaymentFailedIntegrationEvent), paymentFailedType);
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

        Assert.Equal(19, endpoints.Length);
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/v1/pricing/skus/{skuId:guid}/price");
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/v1/pricing/skus/{skuId:guid}");
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/v1/pricing/promotions");
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/v1/pricing/campaigns");
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/v1/pricing/campaigns/{campaignId:guid}/opt-in");
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/v1/pricing/coupons");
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
        IEntityType? couponEntity = dbContext.Model.FindEntityType(typeof(Coupon));
        IEntityType? couponUserUsageEntity = dbContext.Model.FindEntityType(typeof(CouponUserUsage));
        IEntityType? couponRedemptionEntity = dbContext.Model.FindEntityType(typeof(CouponRedemption));
        IEntityType? promotionEntity = dbContext.Model.FindEntityType(typeof(Promotion));
        IEntityType? platformCampaignEntity = dbContext.Model.FindEntityType(typeof(PlatformCampaign));
        IEntityType? promotionBudgetUsageEntity = dbContext.Model.FindEntityType(typeof(PromotionBudgetUsage));

        Assert.NotNull(priceListEntity);
        Assert.NotNull(priceEntryEntity);
        Assert.NotNull(couponEntity);
        Assert.NotNull(couponUserUsageEntity);
        Assert.NotNull(couponRedemptionEntity);
        Assert.NotNull(promotionEntity);
        Assert.NotNull(platformCampaignEntity);
        Assert.NotNull(promotionBudgetUsageEntity);
        Assert.Equal("price_lists", priceListEntity.GetTableName());
        Assert.Equal("price_entries", priceEntryEntity.GetTableName());
        Assert.Equal("coupons", couponEntity.GetTableName());
        Assert.Equal("coupon_user_usages", couponUserUsageEntity.GetTableName());
        Assert.Equal("coupon_redemptions", couponRedemptionEntity.GetTableName());
        Assert.Equal("promotions", promotionEntity.GetTableName());
        Assert.Equal("platform_campaigns", platformCampaignEntity.GetTableName());
        Assert.Equal("promotion_budget_usages", promotionBudgetUsageEntity.GetTableName());
        Assert.NotNull(priceListEntity.FindProperty("xmin"));
        Assert.NotNull(couponEntity.FindProperty("xmin"));
        Assert.NotNull(couponRedemptionEntity.FindProperty("xmin"));
        Assert.NotNull(promotionEntity.FindProperty("xmin"));
        Assert.NotNull(platformCampaignEntity.FindProperty("xmin"));
        Assert.NotNull(promotionBudgetUsageEntity.FindProperty("xmin"));

        IKey? userUsagePk = couponUserUsageEntity.FindPrimaryKey();
        Assert.NotNull(userUsagePk);
        Assert.Equal(2, userUsagePk.Properties.Count);
        Assert.Contains(couponRedemptionEntity.GetIndexes(), idx => idx.IsUnique && idx.GetDatabaseName() == "ux_coupon_redemptions_coupon_order_group");
        Assert.Contains(promotionBudgetUsageEntity.GetIndexes(), idx => idx.IsUnique && idx.GetDatabaseName() == "ux_promotion_budget_usages_promotion_order_group");
        Assert.False(dbContext.Database.HasPendingModelChanges());
    }

    [Fact]
    public void PricingOutboxEventMapper_MapsCouponDomainEventsToStableContracts()
    {
        FakeTimeProvider clock = new(BaseTime);
        PricingOutboxEventMapper mapper = new();
        CouponId couponId = CouponId.New(clock);
        CouponRedemptionId redemptionId = CouponRedemptionId.New(clock);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Money discount = Money.FromMinorUnits(20000, Currency.Egp).Value;

        OutboxEventDescriptor? redeemed = mapper.Map(new CouponRedeemedDomainEvent(
            redemptionId, couponId, storeId, "SAVE20", buyerId, orderGroupId, discount, clock));
        OutboxEventDescriptor? reverted = mapper.Map(new CouponRedemptionRevertedDomainEvent(
            redemptionId, couponId, storeId, "SAVE20", buyerId, orderGroupId, discount, "PaymentFailed", clock));
        OutboxEventDescriptor? exhausted = mapper.Map(new CouponExhaustedDomainEvent(
            couponId, storeId, "SAVE20", globalCap: 1000, usedCount: 1000, clock));

        Assert.Equal(PricingEventTypes.CouponRedeemed, redeemed?.EventType);
        Assert.Equal(PricingEventTypes.CouponRedemptionReverted, reverted?.EventType);
        Assert.Equal(PricingEventTypes.CouponExhausted, exhausted?.EventType);

        PromotionExpiredDomainEvent promoExpired = new(
            PromotionId.New(clock),
            storeId,
            campaignId: null,
            "Flash 10%",
            BaseTime,
            [Guid.CreateVersion7(BaseTime)],
            clock);
        OutboxEventDescriptor? mappedPromoExpired = mapper.Map(promoExpired);
        Assert.Equal(PricingEventTypes.PromotionExpired, mappedPromoExpired?.EventType);
        Assert.IsType<PromotionExpiredIntegrationEvent>(mappedPromoExpired?.Payload);
    }
}
