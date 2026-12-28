using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Application.IntegrationEventHandlers;
using Orbit.Modules.Fulfillment.Application.Shipments.CreateReturnShipment;
using Orbit.Modules.Fulfillment.Application.Shipments.ReceiveReturn;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Fulfillment.Infrastructure.Messaging;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;

namespace Orbit.Modules.Fulfillment.Application.Tests.Shipments;

public sealed class ReturnShipmentFlowTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 20, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OnReturnApproved_WhenReturnApprovedArrives_BooksReturnLabelAndRaisesReturnShipmentCreated()
    {
        TestClock clock = new(BaseTime);
        Guid returnRequestId = Guid.CreateVersion7(BaseTime);
        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid approverId = Guid.CreateVersion7(BaseTime);

        InMemoryPendingShipmentRepo pendingRepo = new();
        await pendingRepo.AddAsync(CreatePending(subOrderId, storeId, buyerId, clock), CancellationToken.None);

        InMemoryShipmentRepo shipmentRepo = new();
        StubCourierGatewayFactory courierFactory = new(Result.Success(new CourierBookingResult(
            "BOSTA",
            "BOSTA-RET-1001",
            "https://labels.orbit.local/bosta/BOSTA-RET-1001.pdf",
            "ext-ret-1001",
            IsManualFallback: false)));

        OnReturnApprovedHandler handler = new(
            pendingRepo,
            shipmentRepo,
            new StubOrderingApi(summary: null),
            courierFactory,
            clock,
            NullLogger<OnReturnApprovedHandler>.Instance);

        ReturnApprovedIntegrationEvent evt = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            returnRequestId,
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            approverId);

        await handler.HandleAsync(BuildContext(evt), CancellationToken.None);

        Assert.Equal(1, courierFactory.CallCount);
        Assert.NotNull(courierFactory.LastRequest);
        Assert.True(courierFactory.LastRequest.IsReturn);
        Assert.Equal($"return-shipment:{subOrderId:D}", courierFactory.LastRequest.IdempotencyKey);

        Shipment stored = Assert.Single(shipmentRepo.Items);
        Assert.Equal(ShipmentDirection.Return, stored.Direction);
        Assert.Equal(ShipmentStatus.ReturnCreated, stored.Status);
        Assert.Equal("BOSTA", stored.TrackingNumber.CarrierCode);
        Assert.Equal("BOSTA-RET-1001", stored.TrackingNumber.Value);

        IDomainEvent domainEvent = Assert.Single(stored.DomainEvents);
        OutboxEventDescriptor? mapped = new FulfillmentOutboxEventMapper().Map(domainEvent);
        Assert.NotNull(mapped);
        Assert.Equal(FulfillmentEventTypes.ReturnShipmentCreated, mapped.EventType);
        ReturnShipmentCreatedIntegrationEvent payload = Assert.IsType<ReturnShipmentCreatedIntegrationEvent>(mapped.Payload);
        Assert.Equal(stored.Id.Value, payload.ShipmentId);
        Assert.Equal(subOrderId, payload.SubOrderId);
        Assert.Equal(storeId, payload.StoreId);
        Assert.Equal("BOSTA-RET-1001", payload.TrackingNumber);
    }

    [Fact]
    public async Task OnReturnApproved_WhenDuplicateEventArrives_SkipsIdempotentlyWithoutRebookingCourier()
    {
        TestClock clock = new(BaseTime);
        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        InMemoryPendingShipmentRepo pendingRepo = new();
        await pendingRepo.AddAsync(CreatePending(subOrderId, storeId, buyerId, clock), CancellationToken.None);

        InMemoryShipmentRepo shipmentRepo = new();
        StubCourierGatewayFactory courierFactory = new(Result.Success(new CourierBookingResult(
            "BOSTA",
            "BOSTA-RET-2002",
            "https://labels.orbit.local/bosta/BOSTA-RET-2002.pdf",
            "ext-ret-2002",
            IsManualFallback: false)));

        OnReturnApprovedHandler handler = new(
            pendingRepo,
            shipmentRepo,
            new StubOrderingApi(summary: null),
            courierFactory,
            clock,
            NullLogger<OnReturnApprovedHandler>.Instance);

        ReturnApprovedIntegrationEvent evt = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            Guid.CreateVersion7(BaseTime),
            subOrderId,
            Guid.CreateVersion7(BaseTime),
            buyerId,
            storeId,
            Guid.CreateVersion7(BaseTime));

        await handler.HandleAsync(BuildContext(evt), CancellationToken.None);
        await handler.HandleAsync(BuildContext(evt with { EventId = Guid.CreateVersion7(BaseTime) }), CancellationToken.None);

        Assert.Single(shipmentRepo.Items);
        Assert.Equal(1, courierFactory.CallCount);
    }

    [Fact]
    public async Task OnReturnApproved_WhenTransientCourierFailure_ThrowsRetryableException_AndEmptyIdsThrowNonRetryable()
    {
        TestClock clock = new(BaseTime);
        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        InMemoryPendingShipmentRepo pendingRepo = new();
        await pendingRepo.AddAsync(CreatePending(subOrderId, storeId, buyerId, clock), CancellationToken.None);

        StubCourierGatewayFactory failingCourier = new(Error.Failure("Fulfillment.CourierUnavailable", "Courier timeout."));
        OnReturnApprovedHandler handler = new(
            pendingRepo,
            new InMemoryShipmentRepo(),
            new StubOrderingApi(summary: null),
            failingCourier,
            clock,
            NullLogger<OnReturnApprovedHandler>.Instance);

        ReturnApprovedIntegrationEvent validEvt = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            Guid.CreateVersion7(BaseTime),
            subOrderId,
            Guid.CreateVersion7(BaseTime),
            buyerId,
            storeId,
            Guid.CreateVersion7(BaseTime));

        Exception retryable = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(BuildContext(validEvt), CancellationToken.None));
        Assert.DoesNotContain("NonRetryable", retryable.GetType().Name, StringComparison.Ordinal);

        ReturnApprovedIntegrationEvent invalidEvt = validEvt with { SubOrderId = Guid.Empty };
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            handler.HandleAsync(BuildContext(invalidEvt), CancellationToken.None));
    }

    [Fact]
    public async Task CreateReturnShipment_EnforcesOwnership_BooksReturnLabel_AndRejectsDuplicate()
    {
        TestClock clock = new(BaseTime);
        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid vendorUserId = Guid.CreateVersion7(BaseTime);
        Guid intruderId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);

        InMemoryPendingShipmentRepo pendingRepo = new();
        await pendingRepo.AddAsync(CreatePending(subOrderId, storeId, buyerId, clock), CancellationToken.None);
        InMemoryShipmentRepo shipmentRepo = new();
        StubCourierGatewayFactory courierFactory = new(Result.Success(new CourierBookingResult(
            "ARAMEX",
            "ARX-RET-3003",
            "https://labels.orbit.local/aramex/ARX-RET-3003.pdf",
            "ext-ret-3003",
            IsManualFallback: false)));

        CreateReturnShipmentCommandHandler handler = new(
            pendingRepo,
            shipmentRepo,
            new StubStoreAccessGateway((s, u) => s == storeId && u == vendorUserId),
            new StubOrderingApi(summary: null),
            courierFactory,
            clock,
            NullLogger<CreateReturnShipmentCommandHandler>.Instance);

        Result<CreateReturnShipmentResponse> denied = await handler.HandleAsync(
            new CreateReturnShipmentCommand(subOrderId, intruderId, IsAdmin: false, CarrierCode: "ARAMEX"),
            CancellationToken.None);
        Assert.True(denied.IsFailure);
        Assert.Equal(ErrorType.Forbidden, denied.Error.Type);
        Assert.Equal(0, courierFactory.CallCount);

        Result<CreateReturnShipmentResponse> created = await handler.HandleAsync(
            new CreateReturnShipmentCommand(subOrderId, vendorUserId, IsAdmin: false, CarrierCode: "ARAMEX"),
            CancellationToken.None);
        Assert.True(created.IsSuccess);
        Assert.Equal("ReturnCreated", created.Value.Status);
        Assert.Equal("ARX-RET-3003", created.Value.TrackingNumber);
        Assert.Equal("https://labels.orbit.local/aramex/ARX-RET-3003.pdf", created.Value.LabelUrl);
        Assert.True(courierFactory.LastRequest?.IsReturn);

        Result<CreateReturnShipmentResponse> duplicate = await handler.HandleAsync(
            new CreateReturnShipmentCommand(subOrderId, vendorUserId, IsAdmin: false, CarrierCode: "ARAMEX"),
            CancellationToken.None);
        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorType.Conflict, duplicate.Error.Type);
        Assert.Equal(1, courierFactory.CallCount);
    }

    [Fact]
    public async Task ReceiveReturn_WhenWarehouseScansParcel_PublishesReturnReceivedOnce_AndEnforcesDirectionAndOwnership()
    {
        TestClock clock = new(BaseTime);
        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid vendorUserId = Guid.CreateVersion7(BaseTime);
        Guid intruderId = Guid.CreateVersion7(BaseTime);

        Shipment returnShipment = Shipment.CreateReturn(
            subOrderId,
            storeId,
            TrackingNumber.Create("BOSTA", "BOSTA-RET-4004").Value,
            clock).Value;
        returnShipment.ClearDomainEvents();

        Shipment outboundShipment = Shipment.CreateOutbound(
            subOrderId,
            storeId,
            TrackingNumber.Create("BOSTA", "BOSTA-OUT-4004").Value,
            clock).Value;
        outboundShipment.ClearDomainEvents();

        InMemoryShipmentRepo shipmentRepo = new();
        await shipmentRepo.AddAsync(returnShipment, CancellationToken.None);
        await shipmentRepo.AddAsync(outboundShipment, CancellationToken.None);

        ReceiveReturnCommandHandler handler = new(
            shipmentRepo,
            new StubStoreAccessGateway((s, u) => s == storeId && u == vendorUserId),
            clock,
            NullLogger<ReceiveReturnCommandHandler>.Instance);

        Result<ReceiveReturnResponse> notFound = await handler.HandleAsync(
            new ReceiveReturnCommand(Guid.CreateVersion7(BaseTime), vendorUserId, IsAdmin: false),
            CancellationToken.None);
        Assert.True(notFound.IsFailure);
        Assert.Equal(ErrorType.NotFound, notFound.Error.Type);

        Result<ReceiveReturnResponse> forbidden = await handler.HandleAsync(
            new ReceiveReturnCommand(returnShipment.Id.Value, intruderId, IsAdmin: false),
            CancellationToken.None);
        Assert.True(forbidden.IsFailure);
        Assert.Equal(ErrorType.Forbidden, forbidden.Error.Type);

        Result<ReceiveReturnResponse> wrongDirection = await handler.HandleAsync(
            new ReceiveReturnCommand(outboundShipment.Id.Value, vendorUserId, IsAdmin: false),
            CancellationToken.None);
        Assert.True(wrongDirection.IsFailure);
        Assert.Equal(ErrorType.Conflict, wrongDirection.Error.Type);

        Result<ReceiveReturnResponse> firstScan = await handler.HandleAsync(
            new ReceiveReturnCommand(returnShipment.Id.Value, vendorUserId, IsAdmin: false, ScanEventId: "scan-001", WarehouseLocation: "Cairo Dock B", Notes: "Sealed box"),
            CancellationToken.None);
        Assert.True(firstScan.IsSuccess);
        Assert.Equal("ReturnReceived", firstScan.Value.Status);
        Assert.Equal("applied", firstScan.Value.Outcome);
        Assert.Equal(BaseTime, firstScan.Value.ReturnReceivedAt);

        Result<ReceiveReturnResponse> duplicateScan = await handler.HandleAsync(
            new ReceiveReturnCommand(returnShipment.Id.Value, vendorUserId, IsAdmin: false, ScanEventId: "scan-001", WarehouseLocation: "Cairo Dock B"),
            CancellationToken.None);
        Assert.True(duplicateScan.IsSuccess);
        Assert.Equal("duplicate", duplicateScan.Value.Outcome);

        IDomainEvent singleEvent = Assert.Single(returnShipment.DomainEvents);
        OutboxEventDescriptor? outbox = new FulfillmentOutboxEventMapper().Map(singleEvent);
        Assert.NotNull(outbox);
        Assert.Equal(FulfillmentEventTypes.ReturnReceived, outbox.EventType);
        ReturnReceivedIntegrationEvent payload = Assert.IsType<ReturnReceivedIntegrationEvent>(outbox.Payload);
        Assert.Equal(returnShipment.Id.Value, payload.ShipmentId);
        Assert.Equal(subOrderId, payload.SubOrderId);
        Assert.Equal(storeId, payload.StoreId);
        Assert.Equal(BaseTime, payload.ReceivedAt);
    }

    private static ConsumeContext<ReturnApprovedIntegrationEvent> BuildContext(ReturnApprovedIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: OrderingEventTypes.ReturnApproved,
            Version: 1,
            OccurredAt: message.OccurredAt,
            AggregateId: message.ReturnRequestId.ToString(),
            AggregateVersion: 1,
            CorrelationId: "corr-ret-1",
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private static PendingShipment CreatePending(Guid subOrderId, Guid storeId, Guid buyerId, TimeProvider clock)
    {
        ShippingAddress address = ShippingAddress.Create(
            "Nadia Omar",
            "+201009991122",
            "22 Maadi St",
            null,
            "Cairo",
            "EG-C",
            "11431",
            "EG").Value;

        return PendingShipment.Materialize(
            subOrderId,
            Guid.CreateVersion7(BaseTime),
            buyerId,
            storeId,
            address,
            Guid.CreateVersion7(BaseTime),
            sourceAggregateVersion: 2,
            BaseTime.AddDays(-2),
            clock).Value;
    }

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

        public CourierBookingRequest? LastRequest { get; private set; }

        public Result<ICourierGateway> Resolve(string? carrierCode) =>
            Error.Validation("Stub.NotImplemented", "Not used in stub.");

        public Task<Result<CourierBookingResult>> CreateShipmentAsync(
            CourierBookingRequest request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            LastRequest = request;
            return Task.FromResult(response);
        }
    }
}
