using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Fulfillment.Contracts;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.Carts.ExpireCarts;
using Orbit.Modules.Ordering.Application.Carts.GetCart;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Application.Orders.CloseReturnWindows;
using Orbit.Modules.Ordering.Application.Returns;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Infrastructure;
using Orbit.Modules.Ordering.Infrastructure.Jobs;
using Orbit.Modules.Ordering.Infrastructure.Messaging;
using Orbit.Modules.Ordering.IntegrationTests.Fixtures;
using Orbit.Modules.Pricing.Contracts;

namespace Orbit.Modules.Ordering.IntegrationTests;

public sealed class OrderingModuleRegistrationSanityTests
{
    [Fact]
    public void AddOrderingModule_RegistersApiCartReadRepoExpiryJobUnitOfWorkAndIntegrationEvents()
    {
        ServiceCollection services = [];
        services.AddLogging();
        services.AddOrbitPersistence();
        services.AddSingleton<IPricingApi>(new ControllablePricingApi());
        services.AddSingleton<IFulfillmentApi>(new ControllableFulfillmentApi());
        services.AddOrderingModule("Host=localhost;Database=orbit_sanity;Username=orbit;Password=orbit");

        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<IOrderingApi>());
        Assert.NotNull(scope.ServiceProvider.GetService<IInventoryCheckoutGateway>());
        Assert.NotNull(scope.ServiceProvider.GetService<IPaymentsCheckoutGateway>());
        Assert.NotNull(scope.ServiceProvider.GetService<ICartReadRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<IOrderReadRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<IReturnReadRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<IVendorsStoreGateway>());
        Assert.NotNull(scope.ServiceProvider.GetService<IExpiredCartBatchClaimer>());
        Assert.NotNull(scope.ServiceProvider.GetService<ExpireCartsJob>());
        Assert.NotNull(scope.ServiceProvider.GetService<IReturnWindowBatchClaimer>());
        Assert.NotNull(scope.ServiceProvider.GetService<CloseReturnWindowsJob>());
        Assert.NotNull(provider.GetService<IUnitOfWorkResolver>());

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterOrderingIntegrationEvents();
        registry.RegisterOrderingConsumedEvents();
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.CheckoutStarted));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.OrderGroupPlaced));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.OrderCancelled));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.ReturnRequested));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.ReturnApproved));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.ReturnRejected));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.ReturnCompleted));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.ReturnWindowClosed));
        Assert.True(registry.IsKnownEventType(FulfillmentEventTypes.ShipmentCreated));
        Assert.True(registry.IsKnownEventType(FulfillmentEventTypes.ShipmentDelivered));
    }
}
