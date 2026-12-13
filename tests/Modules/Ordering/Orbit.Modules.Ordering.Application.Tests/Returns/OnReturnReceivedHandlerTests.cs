using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.IntegrationEventHandlers;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;
using Orbit.Modules.Ordering.Domain.Returns.Events;

using Xunit;

namespace Orbit.Modules.Ordering.Application.Tests.Returns;

public sealed class OnReturnReceivedHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 6, 3, 10, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task ApprovedReturnIsCompletedAndSubOrderMarkedReturnedWhenReturnReceivedArrives()
    {
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        SubOrder subOrder = CreateReturnRequestedSubOrder(buyerId, storeId);
        ReturnRequest returnRequest = CreateApprovedReturn(subOrder, buyerId, storeId);

        FakeReturnRequestRepository returnRepo = new();
        returnRepo.Items.Add(returnRequest);
        FakeSubOrderRepository subOrderRepo = new();
        subOrderRepo.Items.Add(subOrder);

        OnReturnReceivedHandler handler = new(
            returnRepo,
            subOrderRepo,
            _clock,
            NullLogger<OnReturnReceivedHandler>.Instance);

        Guid shipmentId = Guid.CreateVersion7();
        ReturnReceivedIntegrationEvent ev = new(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            shipmentId,
            subOrder.Id.Value,
            storeId,
            _clock.GetUtcNow());

        await handler.HandleAsync(CreateContext(ev), CancellationToken.None);

        Assert.Equal(ReturnStatus.Completed, returnRequest.Status);
        Assert.Equal(returnRequest.MaxRefundableAmount, returnRequest.RefundAmount);
        Assert.Equal(SubOrderStatus.Returned, subOrder.Status);
        ReturnCompletedDomainEvent completedEvent = Assert.Single(
            returnRequest.DomainEvents.OfType<ReturnCompletedDomainEvent>());
        Assert.Equal(returnRequest.MaxRefundableAmount, completedEvent.RefundAmount);

        // Re-delivering the same event is a safe no-op.
        await handler.HandleAsync(CreateContext(ev), CancellationToken.None);
        Assert.Equal(ReturnStatus.Completed, returnRequest.Status);
    }

    [Fact]
    public async Task UnapprovedOrMissingReturnIsIgnoredIdempotently()
    {
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        SubOrder subOrder = CreateReturnRequestedSubOrder(buyerId, storeId);
        ReturnRequest requestedOnly = ReturnRequest.Create(
            subOrder.Id,
            subOrder.OrderGroupId,
            buyerId,
            storeId,
            ReturnReason.WrongItem,
            details: "Wrong color",
            photoUrls: null,
            maxRefundableAmount: subOrder.Total,
            _clock).Value;

        FakeReturnRequestRepository returnRepo = new();
        returnRepo.Items.Add(requestedOnly);
        FakeSubOrderRepository subOrderRepo = new();
        subOrderRepo.Items.Add(subOrder);

        OnReturnReceivedHandler handler = new(
            returnRepo,
            subOrderRepo,
            _clock,
            NullLogger<OnReturnReceivedHandler>.Instance);

        ReturnReceivedIntegrationEvent ev = new(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            Guid.CreateVersion7(),
            subOrder.Id.Value,
            storeId,
            _clock.GetUtcNow());

        await handler.HandleAsync(CreateContext(ev), CancellationToken.None);

        Assert.Equal(ReturnStatus.Requested, requestedOnly.Status);
        Assert.Equal(SubOrderStatus.ReturnRequested, subOrder.Status);
    }

    [Fact]
    public async Task EmptyIdsThrowNonRetryableException()
    {
        OnReturnReceivedHandler handler = new(
            new FakeReturnRequestRepository(),
            new FakeSubOrderRepository(),
            _clock,
            NullLogger<OnReturnReceivedHandler>.Instance);

        ReturnReceivedIntegrationEvent ev = new(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            Guid.Empty,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            _clock.GetUtcNow());

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(
            () => handler.HandleAsync(CreateContext(ev), CancellationToken.None));
    }

    private SubOrder CreateReturnRequestedSubOrder(Guid buyerId, Guid storeId)
    {
        SubOrder subOrder = OrderOperationsHandlerTests.CreatePlacedSubOrder(buyerId, storeId, _clock, "SKU-RET-1");
        Assert.True(subOrder.Confirm(_clock).IsSuccess);
        Assert.True(subOrder.Pack(_clock).IsSuccess);
        Assert.True(subOrder.MarkShipped(Guid.CreateVersion7(), _clock).IsSuccess);
        Assert.True(subOrder.MarkDelivered(_clock).IsSuccess);
        Assert.True(subOrder.RequestReturn(_clock).IsSuccess);
        subOrder.ClearDomainEvents();
        return subOrder;
    }

    private ReturnRequest CreateApprovedReturn(SubOrder subOrder, Guid buyerId, Guid storeId)
    {
        ReturnRequest request = ReturnRequest.Create(
            subOrder.Id,
            subOrder.OrderGroupId,
            buyerId,
            storeId,
            ReturnReason.Defective,
            details: "Does not turn on",
            photoUrls: null,
            maxRefundableAmount: subOrder.Total,
            _clock).Value;
        Assert.True(request.Approve(Guid.CreateVersion7(), _clock).IsSuccess);
        request.ClearDomainEvents();
        return request;
    }

    private static ConsumeContext<ReturnReceivedIntegrationEvent> CreateContext(ReturnReceivedIntegrationEvent ev) =>
        new(
            Message: ev,
            EventId: ev.EventId,
            EventType: FulfillmentEventTypes.ReturnReceived,
            Version: 1,
            OccurredAt: ev.OccurredAt,
            AggregateId: ev.ShipmentId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);
}
