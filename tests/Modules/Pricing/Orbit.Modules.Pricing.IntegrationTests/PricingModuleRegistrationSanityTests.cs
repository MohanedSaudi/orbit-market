using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Pricing.Contracts;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Infrastructure;
using Orbit.Modules.Pricing.Infrastructure.Jobs;

namespace Orbit.Modules.Pricing.IntegrationTests;

public sealed class PricingModuleRegistrationSanityTests
{
    [Fact]
    public void AddPricingModule_RegistersApiExpiryJobUnitOfWorkAndIntegrationEvents()
    {
        ServiceCollection services = [];
        services.AddLogging();
        services.AddOrbitPersistence();
        services.AddPricingModule("Host=localhost;Database=orbit_sanity;Username=orbit;Password=orbit");

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<IPricingApi>());
        Assert.NotNull(scope.ServiceProvider.GetService<ExpirePromotionsJob>());
        Assert.NotNull(provider.GetService<IUnitOfWorkResolver>());

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterPricingIntegrationEvents();
        Assert.True(registry.IsKnownEventType(PricingEventTypes.PriceChanged));
        Assert.True(registry.IsKnownEventType(PricingEventTypes.CouponRedeemed));
        Assert.True(registry.IsKnownEventType(PricingEventTypes.CouponRedemptionReverted));
        Assert.True(registry.IsKnownEventType(PricingEventTypes.CouponExhausted));
        Assert.True(registry.IsKnownEventType(PricingEventTypes.PromotionExpired));
    }
}
