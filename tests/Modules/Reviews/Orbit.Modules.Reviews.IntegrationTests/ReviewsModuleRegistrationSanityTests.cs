using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.Consumers;
using Orbit.Modules.Reviews.Contracts;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;

namespace Orbit.Modules.Reviews.IntegrationTests;

public sealed class ReviewsModuleRegistrationSanityTests
{
    [Fact]
    public void AddReviewsModule_RegistersApiUnitOfWorkAndIntegrationEvents()
    {
        ServiceCollection services = [];
        services.AddLogging();
        services.AddRouting();
        services.AddOrbitPersistence();
        services.AddReviewsAuthorization();
        services.AddReviewsModule("Host=localhost;Database=orbit_sanity;Username=orbit;Password=orbit");

        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<IReviewsApi>());
        Assert.NotNull(provider.GetService<IUnitOfWorkResolver>());

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterReviewsIntegrationEvents();
        registry.RegisterReviewsConsumedEvents();
        Assert.True(registry.IsKnownEventType(ReviewEventTypes.ReviewSubmitted));
        Assert.True(registry.IsKnownEventType(ReviewEventTypes.ReviewPublished));
        Assert.True(registry.IsKnownEventType(ReviewEventTypes.ReviewRejected));
        Assert.True(registry.IsKnownEventType(FulfillmentEventTypes.ShipmentDelivered));
    }
}
