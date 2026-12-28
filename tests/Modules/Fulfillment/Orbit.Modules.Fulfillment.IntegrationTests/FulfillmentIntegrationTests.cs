using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.BuildingBlocks.Testing;
using Orbit.Modules.Fulfillment.Contracts;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Infrastructure;

using Testcontainers.PostgreSql;

namespace Orbit.Modules.Fulfillment.IntegrationTests;

public sealed class FulfillmentIntegrationTests
{
    [Fact]
    public void AddFulfillmentModule_RegistersApiAndIntegrationEvents()
    {
        ServiceCollection services = [];
        services.AddLogging().AddOrbitPersistence().AddSingleton<TimeProvider>(new FakeTimeProvider(DateTimeOffset.UnixEpoch)).AddFulfillmentModule("Host=localhost;Database=orbit_sanity;Username=orbit;Password=orbit");
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetService<IFulfillmentApi>());
        IntegrationEventTypeRegistry registry = new IntegrationEventTypeRegistry().RegisterFulfillmentIntegrationEvents();
        Assert.True(registry.IsKnownEventType(FulfillmentEventTypes.ShipmentCreated) && registry.IsKnownEventType(FulfillmentEventTypes.ReturnReceived));
    }

    [Fact, Trait("Category", "Integration")]
    public async Task Migrations_ApplyCleanly_AndFulfillmentApiQueriesRealPostgres()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
        await postgres.StartAsync(ct);
        ServiceCollection services = [];
        services.AddLogging().AddOrbitPersistence().AddFulfillmentModule(postgres.GetConnectionString());
        await using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        await ((DbContext)scope.ServiceProvider.GetRequiredService(services.First(d => typeof(DbContext).IsAssignableFrom(d.ServiceType)).ServiceType)).Database.MigrateAsync(ct);
        IFulfillmentApi api = scope.ServiceProvider.GetRequiredService<IFulfillmentApi>();
        Assert.Null(await api.GetShipmentBySubOrderIdAsync(Guid.CreateVersion7(), ct));
        Assert.Null(await api.GetPendingShipmentBySubOrderIdAsync(Guid.CreateVersion7(), ct));
    }
}
