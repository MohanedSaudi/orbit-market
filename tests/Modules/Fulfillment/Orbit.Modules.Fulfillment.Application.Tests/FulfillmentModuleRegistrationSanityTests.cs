using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Application.Shipments.CreateReturnShipment;
using Orbit.Modules.Fulfillment.Application.Shipments.CreateShipment;
using Orbit.Modules.Fulfillment.Application.Shipments.ListVendorShipments;
using Orbit.Modules.Fulfillment.Application.Shipments.ProcessCourierWebhook;
using Orbit.Modules.Fulfillment.Application.Shipments.ReceiveReturn;
using Orbit.Modules.Fulfillment.Application.Shipments.TrackShipment;
using Orbit.Modules.Fulfillment.Contracts;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Fulfillment.Infrastructure;
using Orbit.Modules.Fulfillment.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;

namespace Orbit.Modules.Fulfillment.Application.Tests;

public sealed class FulfillmentModuleRegistrationSanityTests
{
    [Fact]
    public void AddFulfillmentModule_RegistersServicesDbModelAndEventTypes()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddOrbitPersistence();
        services.AddScoped<IOrderingApi, NoOpOrderingApi>();
        services.AddFulfillmentModule("Host=localhost;Port=5432;Database=orbit_test;Username=orbit_fulfillment");

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<IShipmentRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<IPendingShipmentRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<IShipmentReadRepository>());
        Assert.NotNull(scope.ServiceProvider.GetService<ICourierWebhookInbox>());
        Assert.NotNull(scope.ServiceProvider.GetService<IFulfillmentStoreAccessGateway>());
        Assert.NotNull(scope.ServiceProvider.GetService<IFulfillmentApi>());
        Assert.NotNull(scope.ServiceProvider.GetService<IFulfillmentUnitOfWork>());
        Assert.NotNull(scope.ServiceProvider.GetService<ICourierGatewayFactory>());
        Assert.NotNull(scope.ServiceProvider.GetService<ICourierWebhookVerifier>());
        Assert.NotNull(scope.ServiceProvider.GetService<IRequestHandler<CreateShipmentCommand, Result<CreateShipmentResponse>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IRequestHandler<CreateReturnShipmentCommand, Result<CreateReturnShipmentResponse>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IRequestHandler<ReceiveReturnCommand, Result<ReceiveReturnResponse>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IRequestHandler<ProcessCourierWebhookCommand, Result<ProcessCourierWebhookResult>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IRequestHandler<TrackShipmentQuery, Result<TrackShipmentResponse>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IRequestHandler<ListVendorShipmentsQuery, Result<ListVendorShipmentsResponse>>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventHandler<OrderConfirmedIntegrationEvent>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IIntegrationEventHandler<ReturnApprovedIntegrationEvent>>());

        ICourierGatewayFactory courierFactory = scope.ServiceProvider.GetRequiredService<ICourierGatewayFactory>();
        Assert.True(courierFactory.Resolve("BOSTA").IsSuccess);
        Assert.True(courierFactory.Resolve("ARAMEX").IsSuccess);
        Assert.True(courierFactory.Resolve("MANUAL").IsSuccess);

        FulfillmentDbContext dbContext = scope.ServiceProvider.GetRequiredService<FulfillmentDbContext>();
        Assert.Equal("fulfillment", dbContext.Schema);
        Assert.False(dbContext.Database.HasPendingModelChanges());

        IEntityType shipmentEntity = dbContext.Model.FindEntityType(typeof(Shipment))!;
        Assert.NotNull(shipmentEntity.FindProperty("xmin"));

        IEntityType trackingEventEntity = dbContext.Model.FindEntityType(typeof(ShipmentTrackingEvent))!;
        Assert.Contains(
            trackingEventEntity.GetIndexes(),
            index => index.IsUnique && index.Properties.Select(p => p.Name).SequenceEqual(["ShipmentId", "ExternalEventId"]));

        IEntityType pendingEntity = dbContext.Model.FindEntityType(typeof(PendingShipment))!;
        Assert.Contains(
            pendingEntity.GetIndexes(),
            index => index.IsUnique && index.Properties.Select(p => p.Name).SequenceEqual(["SubOrderId"]));

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterFulfillmentIntegrationEvents();

        Assert.True(registry.IsKnownEventType(FulfillmentEventTypes.ShipmentCreated));
        Assert.True(registry.IsKnownEventType(FulfillmentEventTypes.ShipmentInTransit));
        Assert.True(registry.IsKnownEventType(FulfillmentEventTypes.ShipmentDelivered));
        Assert.True(registry.IsKnownEventType(FulfillmentEventTypes.DeliveryFailed));
        Assert.True(registry.IsKnownEventType(FulfillmentEventTypes.ReturnShipmentCreated));
        Assert.True(registry.IsKnownEventType(FulfillmentEventTypes.ReturnReceived));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.OrderConfirmed));
        Assert.True(registry.IsKnownEventType(OrderingEventTypes.ReturnApproved));
    }

    private sealed class NoOpOrderingApi : IOrderingApi
    {
        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult<SubOrderSummaryDto?>(null);

        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyerId, Guid skuId, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }
}
