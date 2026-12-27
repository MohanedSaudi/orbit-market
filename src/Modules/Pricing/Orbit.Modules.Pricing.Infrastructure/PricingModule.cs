using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Application.PublicApi;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Pricing.Infrastructure.Coupons;
using Orbit.Modules.Pricing.Infrastructure.Jobs;
using Orbit.Modules.Pricing.Infrastructure.Messaging;
using Orbit.Modules.Pricing.Infrastructure.Persistence;
using Orbit.Modules.Pricing.Infrastructure.PriceLists;
using Orbit.Modules.Pricing.Infrastructure.Promotions;

namespace Orbit.Modules.Pricing.Infrastructure;

public static class PricingModule
{
    public const string ModuleName = "pricing";
    public const string SchemaName = PricingDbContext.SchemaName;

    public static IServiceCollection AddPricingModule(
        this IServiceCollection services,
        string connectionString,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);

        PricingPolicyOptions policyOptions = new();
        configuration?.GetSection(PricingPolicyOptions.SectionName).Bind(policyOptions);
        services.TryAddSingleton(policyOptions);

        services.AddDbContext<PricingDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", PricingDbContext.SchemaName)));

        services.TryAddSingleton<IDbConnectionFactory>(_ =>
            new NpgsqlConnectionFactory(NpgsqlDataSource.Create(connectionString), ownsDataSources: true));

        services.AddScoped<PricingUnitOfWork>();
        services.AddScoped<IPricingUnitOfWork>(sp => sp.GetRequiredService<PricingUnitOfWork>());
        services.AddModuleUnitOfWork<IPricingUnitOfWork, IPricingUnitOfWork>();

        services.AddScoped<IPriceListRepository, PriceListRepository>();
        services.AddScoped<ICouponRepository, CouponRepository>();
        services.AddScoped<IPromotionRepository, PromotionRepository>();
        services.AddScoped<IPricingReadStore, DapperPricingReadStore>();
        services.AddScoped<IAtomicCouponSqlSession, EfCoreAtomicCouponSqlSession>();
        services.AddScoped<IAtomicCouponCounter, AtomicCouponCounter>();
        services.AddScoped<IPricingOutbox, PricingOutbox>();
        services.AddScoped<IPricingApi, PricingApi>();

        services.TryAddSingleton(new ExpirePromotionsOptions());
        services.AddSingleton<ExpirePromotionsJob>();

        services.AddPricingConsumers();

        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IPricingUnitOfWork>());

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterPricingIntegrationEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<PriceChangedIntegrationEvent>(PricingEventTypes.PriceChanged, version: 1);
        registry.Register<CouponRedeemedIntegrationEvent>(PricingEventTypes.CouponRedeemed, version: 1);
        registry.Register<CouponRedemptionRevertedIntegrationEvent>(PricingEventTypes.CouponRedemptionReverted, version: 1);
        registry.Register<CouponExhaustedIntegrationEvent>(PricingEventTypes.CouponExhausted, version: 1);
        registry.Register<PromotionExpiredIntegrationEvent>(PricingEventTypes.PromotionExpired, version: 1);
        registry.Register<PromotionBudgetExhaustedIntegrationEvent>(PricingEventTypes.PromotionBudgetExhausted, version: 1);
        registry.RegisterPricingConsumedEvents();

        return registry;
    }
}
