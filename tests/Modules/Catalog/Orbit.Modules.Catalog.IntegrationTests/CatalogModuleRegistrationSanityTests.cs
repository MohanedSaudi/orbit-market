using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Infrastructure;
using Orbit.Modules.Catalog.Infrastructure.Messaging;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.IntegrationTests;

public sealed class CatalogModuleRegistrationSanityTests
{
    [Fact]
    public void AddCatalogModule_RegistersConsumerQueueUnitOfWorkAndIntegrationEvents()
    {
        ServiceCollection services = [];
        services.AddLogging();
        services.AddOrbitPersistence();
        services.AddCatalogModule("Host=localhost;Database=orbit_sanity;Username=orbit;Password=orbit");

        using ServiceProvider provider = services.BuildServiceProvider();

        IReadOnlyList<ConsumerQueueRegistration> queues = [.. provider.GetServices<ConsumerQueueRegistration>()];
        Assert.Contains(queues, q => string.Equals(q.QueueName, CatalogConsumers.VendorsQueueName, StringComparison.Ordinal));
        Assert.NotNull(provider.GetService<IUnitOfWorkResolver>());

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterCatalogIntegrationEvents();
        Assert.True(registry.IsKnownEventType(CatalogEventTypes.ProductPublished));
        Assert.True(registry.IsKnownEventType(CatalogEventTypes.ProductUnpublished));
        Assert.True(registry.IsKnownEventType(VendorEventTypes.VendorSuspended));
    }
}
