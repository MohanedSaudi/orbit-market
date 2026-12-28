using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Fulfillment.Application.IntegrationEventHandlers;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;

namespace Orbit.Modules.Fulfillment.Application.Tests;

public sealed class OnOrderConfirmedHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_WhenOrderConfirmedArrives_MaterializesPendingShipmentSnapshotOnly()
    {
        TestClock clock = new(BaseTime);
        InMemoryPendingShipmentRepository pendingRepo = new();
        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        StubOrderingApi orderingApi = new(BuildSummary(subOrderId, orderGroupId, buyerId, storeId));

        OnOrderConfirmedHandler handler = new(
            pendingRepo,
            orderingApi,
            clock,
            NullLogger<OnOrderConfirmedHandler>.Instance);

        Guid eventId = Guid.CreateVersion7(BaseTime);
        OrderConfirmedIntegrationEvent evt = new(eventId, BaseTime.AddMinutes(-1), subOrderId, orderGroupId, buyerId, storeId);
        ConsumeContext<OrderConfirmedIntegrationEvent> context = BuildContext(evt, aggregateVersion: 2);

        await handler.HandleAsync(context, CancellationToken.None);

        PendingShipment? stored = await pendingRepo.GetBySubOrderIdAsync(subOrderId, CancellationToken.None);
        Assert.NotNull(stored);
        Assert.Equal(subOrderId, stored.SubOrderId);
        Assert.Equal(orderGroupId, stored.OrderGroupId);
        Assert.Equal(buyerId, stored.BuyerId);
        Assert.Equal(storeId, stored.StoreId);
        Assert.Equal("Ahmed Ali", stored.ShippingAddress.RecipientName);
        Assert.Equal("+201009998877", stored.ShippingAddress.Phone);
        Assert.Equal("Cairo", stored.ShippingAddress.City);
        Assert.Equal("EG-C", stored.ShippingAddress.GovernorateCode);
        Assert.Equal("EG", stored.ShippingAddress.CountryCode);
        Assert.Equal(eventId, stored.SourceEventId);
        Assert.Equal(2, stored.SourceAggregateVersion);
        Assert.Null(stored.BookedShipmentId);
        Assert.Equal(1, orderingApi.CallCount);
    }

    [Fact]
    public async Task HandleAsync_WhenDuplicateOrStaleEventArrives_SkipsIdempotently()
    {
        TestClock clock = new(BaseTime);
        InMemoryPendingShipmentRepository pendingRepo = new();
        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        StubOrderingApi orderingApi = new(BuildSummary(subOrderId, orderGroupId, buyerId, storeId));

        OnOrderConfirmedHandler handler = new(
            pendingRepo,
            orderingApi,
            clock,
            NullLogger<OnOrderConfirmedHandler>.Instance);

        OrderConfirmedIntegrationEvent first = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            subOrderId,
            orderGroupId,
            buyerId,
            storeId);

        await handler.HandleAsync(BuildContext(first, aggregateVersion: 5), CancellationToken.None);
        await handler.HandleAsync(BuildContext(first, aggregateVersion: 5), CancellationToken.None);

        OrderConfirmedIntegrationEvent stale = first with { EventId = Guid.CreateVersion7(BaseTime) };
        await handler.HandleAsync(BuildContext(stale, aggregateVersion: 3), CancellationToken.None);

        Assert.Single(pendingRepo.Items);
        Assert.Equal(1, orderingApi.CallCount);
    }

    [Fact]
    public async Task HandleAsync_WhenSubOrderMissingInOrdering_ThrowsNonRetryableException()
    {
        TestClock clock = new(BaseTime);
        InMemoryPendingShipmentRepository pendingRepo = new();
        StubOrderingApi orderingApi = new(summary: null);

        OnOrderConfirmedHandler handler = new(
            pendingRepo,
            orderingApi,
            clock,
            NullLogger<OnOrderConfirmedHandler>.Instance);

        OrderConfirmedIntegrationEvent evt = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime));

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            handler.HandleAsync(BuildContext(evt, aggregateVersion: 1), CancellationToken.None));
        Assert.Empty(pendingRepo.Items);
    }

    [Fact]
    public async Task HandleAsync_WhenSubOrderIdIsEmpty_ThrowsNonRetryableException()
    {
        TestClock clock = new(BaseTime);
        InMemoryPendingShipmentRepository pendingRepo = new();
        StubOrderingApi orderingApi = new(summary: null);

        OnOrderConfirmedHandler handler = new(
            pendingRepo,
            orderingApi,
            clock,
            NullLogger<OnOrderConfirmedHandler>.Instance);

        OrderConfirmedIntegrationEvent evt = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            Guid.Empty,
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime));

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            handler.HandleAsync(BuildContext(evt, aggregateVersion: 1), CancellationToken.None));
    }

    private static ConsumeContext<OrderConfirmedIntegrationEvent> BuildContext(
        OrderConfirmedIntegrationEvent message,
        long aggregateVersion) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: OrderingEventTypes.OrderConfirmed,
            Version: 1,
            OccurredAt: message.OccurredAt,
            AggregateId: message.SubOrderId.ToString(),
            AggregateVersion: aggregateVersion,
            CorrelationId: "corr-1",
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private static SubOrderSummaryDto BuildSummary(
        Guid subOrderId,
        Guid orderGroupId,
        Guid buyerId,
        Guid storeId) =>
        new(
            SubOrderId: subOrderId,
            OrderGroupId: orderGroupId,
            BuyerId: buyerId,
            StoreId: storeId,
            Status: "Confirmed",
            SubtotalMinorUnits: 50000,
            ShippingFeeMinorUnits: 5000,
            TotalMinorUnits: 55000,
            CurrencyCode: "EGP",
            ShippingAddress: new OrderAddressDto(
                "Ahmed Ali",
                "+201009998877",
                "15 Zamalek St",
                "Floor 3",
                "Cairo",
                "EG-C",
                "11211",
                "EG"),
            PlacedAt: BaseTime.AddMinutes(-5),
            ReturnWindowClosesAt: null,
            Lines: []);

    private sealed class TestClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class InMemoryPendingShipmentRepository : IPendingShipmentRepository
    {
        public List<PendingShipment> Items { get; } = [];

        public Task<PendingShipment?> GetBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult(Items.FirstOrDefault(item => item.SubOrderId == subOrderId));

        public Task<IReadOnlyList<PendingShipment>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PendingShipment>>([.. Items.Where(item => item.BuyerId == buyerId)]);

        public Task AddAsync(PendingShipment pendingShipment, CancellationToken cancellationToken)
        {
            Items.Add(pendingShipment);
            return Task.CompletedTask;
        }
    }

    private sealed class StubOrderingApi(SubOrderSummaryDto? summary) : IOrderingApi
    {
        public int CallCount { get; private set; }

        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid subOrderId, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(summary);
        }

        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyerId, Guid skuId, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }
}
