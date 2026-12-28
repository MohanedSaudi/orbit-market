using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Application.Shipments.CreateShipment;
using Orbit.Modules.Fulfillment.Application.Shipments.ListVendorShipments;
using Orbit.Modules.Fulfillment.Application.Shipments.ProcessCourierWebhook;
using Orbit.Modules.Fulfillment.Application.Shipments.TrackShipment;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Fulfillment.Infrastructure.Messaging;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;

namespace Orbit.Modules.Fulfillment.Application.Tests.Shipments;

public sealed class ShipmentUseCasesHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CreateShipment_WhenVendorOwnsStoreAndSubOrderPacked_BooksAndRaisesShipmentCreatedOutboxEvent()
    {
        TestClock clock = new(BaseTime);
        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid vendorUserId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        InMemoryPendingShipmentRepo pendingRepo = new();
        PendingShipment pending = CreatePending(subOrderId, storeId, buyerId, clock);
        await pendingRepo.AddAsync(pending, CancellationToken.None);

        InMemoryShipmentRepo shipmentRepo = new();
        StubStoreAccessGateway storeAccess = new((s, u) => s == storeId && u == vendorUserId);
        StubOrderingApi orderingApi = new(BuildSummary(subOrderId, storeId, buyerId, "Packed"));
        StubCourierGatewayFactory courierFactory = new(Result.Success(new CourierBookingResult(
            "BOSTA",
            "BOSTA-EG-123456",
            "https://labels.orbit.local/shipments/bosta-123456.pdf",
            "ext-123",
            IsManualFallback: false)));

        CreateShipmentCommandHandler handler = new(
            pendingRepo,
            shipmentRepo,
            storeAccess,
            orderingApi,
            courierFactory,
            clock,
            NullLogger<CreateShipmentCommandHandler>.Instance);

        Result<CreateShipmentResponse> result = await handler.HandleAsync(
            new CreateShipmentCommand(subOrderId, vendorUserId, IsAdmin: false, CarrierCode: "BOSTA"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(subOrderId, result.Value.SubOrderId);
        Assert.Equal(storeId, result.Value.StoreId);
        Assert.Equal("BOSTA", result.Value.CarrierCode);
        Assert.Equal("BOSTA-EG-123456", result.Value.TrackingNumber);
        Assert.Equal("Created", result.Value.Status);
        Assert.Equal(result.Value.ShipmentId, pending.BookedShipmentId?.Value);
        Assert.Equal(1, courierFactory.CallCount);

        Shipment stored = Assert.Single(shipmentRepo.Items);
        IDomainEvent domainEvent = Assert.Single(stored.DomainEvents);
        OutboxEventDescriptor? mapped = new FulfillmentOutboxEventMapper().Map(domainEvent);
        Assert.NotNull(mapped);
        Assert.Equal(FulfillmentEventTypes.ShipmentCreated, mapped.EventType);
        ShipmentCreatedIntegrationEvent payload = Assert.IsType<ShipmentCreatedIntegrationEvent>(mapped.Payload);
        Assert.Equal(stored.Id.Value, payload.ShipmentId);
        Assert.Equal(subOrderId, payload.SubOrderId);
    }

    [Fact]
    public async Task CreateShipment_WhenActorDoesNotOwnStore_ReturnsForbiddenWithoutBookingCourier()
    {
        TestClock clock = new(BaseTime);
        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        InMemoryPendingShipmentRepo pendingRepo = new();
        await pendingRepo.AddAsync(CreatePending(subOrderId, storeId, Guid.CreateVersion7(BaseTime), clock), CancellationToken.None);

        StubCourierGatewayFactory courierFactory = new(Result.Success(new CourierBookingResult("BOSTA", "BOSTA-9999", "https://labels.orbit.local/a.pdf", null, false)));
        CreateShipmentCommandHandler handler = new(
            pendingRepo,
            new InMemoryShipmentRepo(),
            new StubStoreAccessGateway((_, _) => false),
            new StubOrderingApi(BuildSummary(subOrderId, storeId, Guid.CreateVersion7(BaseTime), "Packed")),
            courierFactory,
            clock,
            NullLogger<CreateShipmentCommandHandler>.Instance);

        Result<CreateShipmentResponse> result = await handler.HandleAsync(
            new CreateShipmentCommand(subOrderId, Guid.CreateVersion7(BaseTime), IsAdmin: false),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Forbidden, result.Error.Type);
        Assert.Equal(0, courierFactory.CallCount);
    }

    [Theory]
    [InlineData("Confirmed")]
    [InlineData("Cancelled")]
    public async Task CreateShipment_WhenSubOrderIsNotPacked_ReturnsConflictWithoutBookingCourier(string status)
    {
        TestClock clock = new(BaseTime);
        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid vendorUserId = Guid.CreateVersion7(BaseTime);
        InMemoryPendingShipmentRepo pendingRepo = new();
        await pendingRepo.AddAsync(CreatePending(subOrderId, storeId, Guid.CreateVersion7(BaseTime), clock), CancellationToken.None);

        StubCourierGatewayFactory courierFactory = new(Result.Success(new CourierBookingResult("BOSTA", "BOSTA-9999", "https://labels.orbit.local/a.pdf", null, false)));
        CreateShipmentCommandHandler handler = new(
            pendingRepo,
            new InMemoryShipmentRepo(),
            new StubStoreAccessGateway((_, _) => true),
            new StubOrderingApi(BuildSummary(subOrderId, storeId, Guid.CreateVersion7(BaseTime), status)),
            courierFactory,
            clock,
            NullLogger<CreateShipmentCommandHandler>.Instance);

        Result<CreateShipmentResponse> result = await handler.HandleAsync(
            new CreateShipmentCommand(subOrderId, vendorUserId, IsAdmin: false),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Conflict, result.Error.Type);
        Assert.Equal("Fulfillment.SubOrderNotPacked", result.Error.Code);
        Assert.Equal(0, courierFactory.CallCount);
    }

    [Fact]
    public async Task ProcessCourierWebhook_DuplicateDeliveredWebhook_InboxDeduplicatesAndPublishesShipmentDeliveredOnce()
    {
        TestClock clock = new(BaseTime);
        Shipment shipment = Shipment.CreateOutbound(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            TrackingNumber.Create("BOSTA", "BOSTA-EG-555001").Value,
            clock).Value;
        shipment.ClearDomainEvents();

        InMemoryShipmentRepo shipmentRepo = new();
        await shipmentRepo.AddAsync(shipment, CancellationToken.None);
        InMemoryCourierWebhookInbox inbox = new();

        ProcessCourierWebhookCommandHandler handler = new(
            inbox,
            shipmentRepo,
            clock,
            NullLogger<ProcessCourierWebhookCommandHandler>.Instance);

        VerifiedCourierWebhook webhook = new(
            "BOSTA",
            "evt-bosta-deliv-1",
            "BOSTA-EG-555001",
            CourierWebhookStatus.Delivered,
            "Cairo",
            "Signed by buyer",
            BaseTime);

        Result<ProcessCourierWebhookResult> first = await handler.HandleAsync(
            new ProcessCourierWebhookCommand(webhook, """{"eventId":"evt-bosta-deliv-1"}"""),
            CancellationToken.None);
        Result<ProcessCourierWebhookResult> second = await handler.HandleAsync(
            new ProcessCourierWebhookCommand(webhook, """{"eventId":"evt-bosta-deliv-1"}"""),
            CancellationToken.None);

        Assert.True(first.IsSuccess);
        Assert.False(first.Value.WasDuplicate);
        Assert.Equal("processed", first.Value.Outcome);
        Assert.Equal(ShipmentStatus.Delivered, shipment.Status);

        Assert.True(second.IsSuccess);
        Assert.True(second.Value.WasDuplicate);
        Assert.Equal("duplicate", second.Value.Outcome);

        IDomainEvent singleEvent = Assert.Single(shipment.DomainEvents);
        OutboxEventDescriptor? outbox = new FulfillmentOutboxEventMapper().Map(singleEvent);
        Assert.NotNull(outbox);
        Assert.Equal(FulfillmentEventTypes.ShipmentDelivered, outbox.EventType);
    }

    [Fact]
    public async Task ProcessCourierWebhook_InTransitAndDeliveryFailed_MapsMatchingOutboxEvents_AndUnknownReturnsNotFound()
    {
        TestClock clock = new(BaseTime);
        Shipment shipment = Shipment.CreateOutbound(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            TrackingNumber.Create("ARAMEX", "ARX-EG-777001").Value,
            clock).Value;
        shipment.ClearDomainEvents();

        InMemoryShipmentRepo shipmentRepo = new();
        await shipmentRepo.AddAsync(shipment, CancellationToken.None);
        InMemoryCourierWebhookInbox inbox = new();
        ProcessCourierWebhookCommandHandler handler = new(
            inbox,
            shipmentRepo,
            clock,
            NullLogger<ProcessCourierWebhookCommandHandler>.Instance);

        Result<ProcessCourierWebhookResult> transit = await handler.HandleAsync(
            new ProcessCourierWebhookCommand(
                new VerifiedCourierWebhook("ARAMEX", "evt-1", "ARX-EG-777001", CourierWebhookStatus.InTransit, "Giza", "Left hub", BaseTime),
                "{}"),
            CancellationToken.None);
        Result<ProcessCourierWebhookResult> failed = await handler.HandleAsync(
            new ProcessCourierWebhookCommand(
                new VerifiedCourierWebhook("ARAMEX", "evt-2", "ARX-EG-777001", CourierWebhookStatus.DeliveryFailed, "Giza", "Buyer unreachable", BaseTime.AddHours(2)),
                "{}"),
            CancellationToken.None);
        Result<ProcessCourierWebhookResult> missing = await handler.HandleAsync(
            new ProcessCourierWebhookCommand(
                new VerifiedCourierWebhook("ARAMEX", "evt-3", "ARX-EG-UNKNOWN", CourierWebhookStatus.Delivered, null, null, BaseTime.AddHours(3)),
                "{}"),
            CancellationToken.None);

        Assert.True(transit.IsSuccess);
        Assert.True(failed.IsSuccess);
        Assert.True(missing.IsFailure);
        Assert.Equal(ErrorType.NotFound, missing.Error.Type);

        FulfillmentOutboxEventMapper mapper = new();
        string[] types = [.. shipment.DomainEvents.Select(e => mapper.Map(e)!.EventType)];
        Assert.Equal([FulfillmentEventTypes.ShipmentInTransit, FulfillmentEventTypes.DeliveryFailed], types);
    }

    [Fact]
    public async Task TrackShipment_EnforcesBuyerVendorOrAdminAccess()
    {
        Guid shipmentId = Guid.CreateVersion7(BaseTime);
        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid vendorId = Guid.CreateVersion7(BaseTime);
        Guid intruderId = Guid.CreateVersion7(BaseTime);

        ShipmentTrackingRecord record = new(
            shipmentId,
            subOrderId,
            storeId,
            buyerId,
            "Outbound",
            "InTransit",
            "BOSTA",
            "BOSTA-EG-111",
            BaseTime,
            BaseTime,
            null,
            null,
            [new ShipmentTrackingEventRecord("evt-1", "InTransit", "Cairo", "Departed", BaseTime, BaseTime)]);

        TrackShipmentQueryHandler handler = new(
            new StubShipmentReadRepo(record, []),
            new StubStoreAccessGateway((s, u) => s == storeId && u == vendorId),
            NullLogger<TrackShipmentQueryHandler>.Instance);

        Assert.True((await handler.HandleAsync(new TrackShipmentQuery(shipmentId, buyerId, IsAdmin: false), CancellationToken.None)).IsSuccess);
        Assert.True((await handler.HandleAsync(new TrackShipmentQuery(shipmentId, vendorId, IsAdmin: false), CancellationToken.None)).IsSuccess);
        Assert.True((await handler.HandleAsync(new TrackShipmentQuery(shipmentId, intruderId, IsAdmin: true), CancellationToken.None)).IsSuccess);

        Result<TrackShipmentResponse> denied = await handler.HandleAsync(
            new TrackShipmentQuery(shipmentId, intruderId, IsAdmin: false),
            CancellationToken.None);
        Assert.True(denied.IsFailure);
        Assert.Equal(ErrorType.Forbidden, denied.Error.Type);
    }

    [Fact]
    public async Task ListVendorShipments_EnforcesStoreMembershipAndFiltersByStatus()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid vendorId = Guid.CreateVersion7(BaseTime);
        Guid otherUserId = Guid.CreateVersion7(BaseTime);

        VendorShipmentSummary item = new(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            storeId,
            "Outbound",
            "Delivered",
            "BOSTA",
            "BOSTA-EG-222",
            BaseTime,
            BaseTime,
            BaseTime,
            null);

        ListVendorShipmentsQueryHandler handler = new(
            new StubShipmentReadRepo(null, [item]),
            new StubStoreAccessGateway((s, u) => s == storeId && u == vendorId),
            NullLogger<ListVendorShipmentsQueryHandler>.Instance);

        Result<ListVendorShipmentsResponse> ok = await handler.HandleAsync(
            new ListVendorShipmentsQuery(storeId, vendorId, IsAdmin: false, Status: "Delivered", Limit: 25),
            CancellationToken.None);
        Result<ListVendorShipmentsResponse> denied = await handler.HandleAsync(
            new ListVendorShipmentsQuery(storeId, otherUserId, IsAdmin: false, Status: null, Limit: 25),
            CancellationToken.None);

        Assert.True(ok.IsSuccess);
        Assert.Single(ok.Value.Shipments);
        Assert.True(denied.IsFailure);
        Assert.Equal(ErrorType.Forbidden, denied.Error.Type);
    }

    [Fact]
    public void CourierWebhookInbox_ComputeDeterministicEventId_IsStableAndCarrierScoped()
    {
        Guid first = CourierWebhookInbox.ComputeDeterministicEventId("bosta", "evt-100");
        Guid second = CourierWebhookInbox.ComputeDeterministicEventId("BOSTA", " evt-100 ");
        Guid otherCarrier = CourierWebhookInbox.ComputeDeterministicEventId("ARAMEX", "evt-100");

        Assert.Equal(first, second);
        Assert.NotEqual(first, otherCarrier);
    }

    private static PendingShipment CreatePending(Guid subOrderId, Guid storeId, Guid buyerId, TimeProvider clock)
    {
        ShippingAddress address = ShippingAddress.Create(
            "Mona Hassan",
            "+201001234567",
            "15 Tahrir St",
            null,
            "Cairo",
            "EG-C",
            "11511",
            "EG").Value;

        return PendingShipment.Materialize(
            subOrderId,
            Guid.CreateVersion7(BaseTime),
            buyerId,
            storeId,
            address,
            Guid.CreateVersion7(BaseTime),
            sourceAggregateVersion: 2,
            BaseTime.AddMinutes(-5),
            clock).Value;
    }

    private static SubOrderSummaryDto BuildSummary(Guid subOrderId, Guid storeId, Guid buyerId, string status) =>
        new(
            subOrderId,
            Guid.CreateVersion7(BaseTime),
            buyerId,
            storeId,
            status,
            10_000,
            500,
            10_500,
            "EGP",
            new OrderAddressDto("Mona Hassan", "+201001234567", "15 Tahrir St", null, "Cairo", "EG-C", "11511", "EG"),
            BaseTime.AddMinutes(-10),
            null,
            []);

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class InMemoryPendingShipmentRepo : IPendingShipmentRepository
    {
        private readonly Dictionary<Guid, PendingShipment> _items = [];

        public Task<PendingShipment?> GetBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult(_items.GetValueOrDefault(subOrderId));

        public Task<IReadOnlyList<PendingShipment>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PendingShipment>>([.. _items.Values.Where(item => item.BuyerId == buyerId)]);

        public Task AddAsync(PendingShipment pendingShipment, CancellationToken cancellationToken)
        {
            _items[pendingShipment.SubOrderId] = pendingShipment;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryShipmentRepo : IShipmentRepository
    {
        public List<Shipment> Items { get; } = [];

        public Task<Shipment?> GetByIdAsync(ShipmentId id, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(s => s.Id == id));

        public Task<Shipment?> GetBySubOrderIdAsync(Guid subOrderId, ShipmentDirection direction, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(s => s.SubOrderId == subOrderId && s.Direction == direction));

        public Task<Shipment?> GetByTrackingNumberAsync(TrackingNumber trackingNumber, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(s => s.TrackingNumber == trackingNumber));

        public Task AddAsync(Shipment shipment, CancellationToken cancellationToken)
        {
            Items.Add(shipment);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryCourierWebhookInbox : ICourierWebhookInbox
    {
        private readonly HashSet<Guid> _seen = [];

        public Task<CourierWebhookInboxOutcome> TryAcquireAsync(
            VerifiedCourierWebhook webhook,
            string rawPayload,
            CancellationToken cancellationToken)
        {
            Guid id = CourierWebhookInbox.ComputeDeterministicEventId(webhook.CarrierCode, webhook.ExternalEventId);
            return Task.FromResult(_seen.Add(id) ? CourierWebhookInboxOutcome.Acquired : CourierWebhookInboxOutcome.Duplicate);
        }
    }

    private sealed class StubStoreAccessGateway(Func<Guid, Guid, bool> predicate) : IFulfillmentStoreAccessGateway
    {
        public Task<Result<bool>> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(predicate(storeId, userId)));
    }

    private sealed class StubOrderingApi(SubOrderSummaryDto? summary) : IOrderingApi
    {
        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult(summary);

        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyerId, Guid skuId, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }

    private sealed class StubCourierGatewayFactory(Result<CourierBookingResult> response) : ICourierGatewayFactory
    {
        public int CallCount { get; private set; }

        public Result<ICourierGateway> Resolve(string? carrierCode) =>
            Error.Validation("Stub.NotImplemented", "Not used in stub.");

        public Task<Result<CourierBookingResult>> CreateShipmentAsync(
            CourierBookingRequest request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(response);
        }
    }

    private sealed class StubShipmentReadRepo(
        ShipmentTrackingRecord? trackingRecord,
        IReadOnlyList<VendorShipmentSummary> vendorShipments) : IShipmentReadRepository
    {
        public Task<ShipmentTrackingRecord?> GetTrackingAsync(Guid shipmentId, CancellationToken cancellationToken) =>
            Task.FromResult(trackingRecord is not null && trackingRecord.ShipmentId == shipmentId ? trackingRecord : null);

        public Task<IReadOnlyList<VendorShipmentSummary>> ListVendorShipmentsAsync(
            Guid storeId,
            string? statusFilter,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VendorShipmentSummary>>(
                [.. vendorShipments
                    .Where(s => s.StoreId == storeId && (statusFilter is null || string.Equals(s.Status, statusFilter, StringComparison.OrdinalIgnoreCase)))
                    .Take(limit)]);
    }
}
