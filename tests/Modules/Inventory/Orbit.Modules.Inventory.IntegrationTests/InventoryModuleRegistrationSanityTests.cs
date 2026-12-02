using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Infrastructure;
using Orbit.Modules.Inventory.Infrastructure.Jobs;

namespace Orbit.Modules.Inventory.IntegrationTests;

public sealed class InventoryModuleRegistrationSanityTests
{
    [Fact]
    public void AddInventoryModule_RegistersApiExpiryJobUnitOfWorkAndIntegrationEvents()
    {
        ServiceCollection services = [];
        services.AddLogging();
        services.AddOrbitPersistence();
        services.AddInventoryModule("Host=localhost;Database=orbit_sanity;Username=orbit;Password=orbit");

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<IInventoryApi>());
        Assert.NotNull(scope.ServiceProvider.GetService<ExpireReservationsJob>());
        Assert.NotNull(provider.GetService<IUnitOfWorkResolver>());

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterInventoryIntegrationEvents();
        Assert.True(registry.IsKnownEventType(InventoryEventTypes.StockReserved));
        Assert.True(registry.IsKnownEventType(InventoryEventTypes.StockReservationFailed));
        Assert.True(registry.IsKnownEventType(InventoryEventTypes.ReservationExpired));
    }
}
