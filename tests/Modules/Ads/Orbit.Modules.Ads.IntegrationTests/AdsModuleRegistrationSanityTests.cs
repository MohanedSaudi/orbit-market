using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Ads.Infrastructure;
using Orbit.Modules.Ads.Infrastructure.Jobs;

namespace Orbit.Modules.Ads.IntegrationTests;

public sealed class AdsModuleRegistrationSanityTests
{
    [Fact]
    public void AddAdsModule_RegistersDispatcherUnitOfWorkJobsAndIntegrationEvents()
    {
        ServiceCollection services = [];
        services.AddLogging();
        services.AddOrbitPersistence();
        services.AddAdsModule("Host=localhost;Database=orbit_ads_sanity;Username=orbit;Password=orbit");

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<IDispatcher>());
        Assert.NotNull(scope.ServiceProvider.GetService<ExpirePlacementsJob>());
        Assert.NotNull(scope.ServiceProvider.GetService<DailyBudgetResetJob>());
        Assert.NotNull(scope.ServiceProvider.GetService<AdSpendSettlementJob>());
        Assert.NotNull(provider.GetService<IUnitOfWorkResolver>());

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterAdsIntegrationEvents();
        Assert.True(registry.IsKnownEventType(AdsEventTypes.CampaignBudgetExhausted));
        Assert.True(registry.IsKnownEventType(AdsEventTypes.AdClickCharged));
        Assert.True(registry.IsKnownEventType(AdsEventTypes.InvalidClickDiscarded));
        Assert.True(registry.IsKnownEventType(AdsEventTypes.PlacementBooked));
        Assert.True(registry.IsKnownEventType(AdsEventTypes.AdSpendSettled));
    }
}
