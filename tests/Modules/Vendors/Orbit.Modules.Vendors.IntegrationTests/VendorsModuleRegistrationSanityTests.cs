using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Infrastructure;

namespace Orbit.Modules.Vendors.IntegrationTests;

public sealed class VendorsModuleRegistrationSanityTests
{
    [Fact]
    public void AddVendorsModule_RegistersPublicApiUnitOfWorkAndIntegrationEvents()
    {
        ServiceCollection services = [];
        services.AddLogging();
        services.AddOrbitPersistence();
        services.AddVendorsModule("Host=localhost;Database=orbit_sanity;Username=orbit;Password=orbit");

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<IVendorsApi>());
        Assert.NotNull(scope.ServiceProvider.GetService<IUnitOfWorkResolver>());

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterVendorsIntegrationEvents();
        Assert.True(registry.IsKnownEventType(VendorEventTypes.VendorApproved));
        Assert.True(registry.IsKnownEventType(VendorEventTypes.VendorSuspended));
    }
}
