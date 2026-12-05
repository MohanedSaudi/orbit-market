using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Fulfillment.Domain.Shipments.Events;

namespace Orbit.Modules.Fulfillment.Domain.Tests;

public sealed class ShipmentAggregateTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateOutbound_WithValidArguments_InitializesCreatedAndRaisesShipmentCreated()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        TrackingNumber tracking = TrackingNumber.Create("bosta", "BST-900001").Value;

        Result<Shipment> result = Shipment.CreateOutbound(subOrderId, storeId, tracking, clock);

        Assert.True(result.IsSuccess);
        Shipment shipment = result.Value;
        Assert.Equal(ShipmentDirection.Outbound, shipment.Direction);
        Assert.Equal(ShipmentStatus.Created, shipment.Status);
        Assert.Equal(subOrderId, shipment.SubOrderId);
        Assert.Equal(storeId, shipment.StoreId);
        Assert.Equal(tracking, shipment.TrackingNumber);
        Assert.Equal(BaseTime, shipment.CreatedAt);
        Assert.Null(shipment.DeliveredAt);

        ShipmentCreatedDomainEvent domainEvent = Assert.Single(shipment.DomainEvents.OfType<ShipmentCreatedDomainEvent>());
        Assert.Equal(shipment.Id, domainEvent.ShipmentId);
        Assert.Equal(subOrderId, domainEvent.SubOrderId);
    }

    [Fact]
    public void MarkDelivered_ThenOutOfOrderInTransitArrives_DoesNotRegressStatusOrRaiseEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        Shipment shipment = CreateValidOutboundShipment(clock);
        shipment.ClearDomainEvents();

        clock.Advance(TimeSpan.FromHours(4));
        Result<TrackingUpdateOutcome> delivered = shipment.MarkDelivered(
            "evt-delivered-1",
            "Cairo Hub",
            "Signed by recipient",
            clock.GetUtcNow(),
            clock);

        Assert.True(delivered.IsSuccess);
        Assert.Equal(TrackingUpdateOutcome.Applied, delivered.Value);
        Assert.Equal(ShipmentStatus.Delivered, shipment.Status);
        Assert.Equal(clock.GetUtcNow(), shipment.DeliveredAt);
        Assert.Single(shipment.DomainEvents.OfType<ShipmentDeliveredDomainEvent>());

        shipment.ClearDomainEvents();

        DateTimeOffset staleOccurredAt = BaseTime.AddHours(2);
        clock.Advance(TimeSpan.FromMinutes(15));
        Result<TrackingUpdateOutcome> outOfOrder = shipment.MarkInTransit(
            "evt-transit-late",
            "Giza Sorting Facility",
            "Departed hub",
            staleOccurredAt,
            clock);

        Assert.True(outOfOrder.IsSuccess);
        Assert.Equal(TrackingUpdateOutcome.IgnoredOutOfOrder, outOfOrder.Value);
        Assert.Equal(ShipmentStatus.Delivered, shipment.Status);
        Assert.Empty(shipment.DomainEvents);
        Assert.Equal(2, shipment.TrackingEvents.Count);
    }

    [Fact]
    public void RecordTrackingUpdate_WithDuplicateExternalEventId_DeduplicatesWithoutDuplicateEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        Shipment shipment = CreateValidOutboundShipment(clock);
        shipment.ClearDomainEvents();

        clock.Advance(TimeSpan.FromHours(1));
        Result<TrackingUpdateOutcome> first = shipment.MarkInTransit(
            "  EVT-100  ",
            "Nasr City",
            "Picked up",
            clock.GetUtcNow(),
            clock);

        Assert.True(first.IsSuccess);
        Assert.Equal(TrackingUpdateOutcome.Applied, first.Value);
        Assert.Equal(ShipmentStatus.InTransit, shipment.Status);
        Assert.Single(shipment.DomainEvents.OfType<ShipmentInTransitDomainEvent>());

        shipment.ClearDomainEvents();

        Result<TrackingUpdateOutcome> duplicate = shipment.MarkInTransit(
            "EVT-100",
            "Nasr City",
            "Picked up",
            clock.GetUtcNow(),
            clock);

        Assert.True(duplicate.IsSuccess);
        Assert.Equal(TrackingUpdateOutcome.Duplicate, duplicate.Value);
        Assert.Equal(ShipmentStatus.InTransit, shipment.Status);
        Assert.Empty(shipment.DomainEvents);
        Assert.Single(shipment.TrackingEvents);
    }

    [Fact]
    public void MarkDeliveryFailed_FromInTransit_TransitionsToFailedAndBlocksLaterDelivered()
    {
        FakeTimeProvider clock = new(BaseTime);
        Shipment shipment = CreateValidOutboundShipment(clock);
        shipment.MarkInTransit("evt-1", "Cairo", "In transit", BaseTime.AddHours(1), clock);
        shipment.ClearDomainEvents();

        clock.Advance(TimeSpan.FromHours(5));
        Result<TrackingUpdateOutcome> failed = shipment.MarkDeliveryFailed(
            "evt-fail-1",
            "Cairo",
            "Customer unreachable after 3 attempts",
            clock.GetUtcNow(),
            clock);

        Assert.True(failed.IsSuccess);
        Assert.Equal(TrackingUpdateOutcome.Applied, failed.Value);
        Assert.Equal(ShipmentStatus.DeliveryFailed, shipment.Status);
        DeliveryFailedDomainEvent failedEvent = Assert.Single(shipment.DomainEvents.OfType<DeliveryFailedDomainEvent>());
        Assert.Equal("Customer unreachable after 3 attempts", failedEvent.Reason);

        shipment.ClearDomainEvents();

        Result<TrackingUpdateOutcome> afterTerminal = shipment.MarkDelivered(
            "evt-deliv-2",
            "Cairo",
            "Late webhook",
            clock.GetUtcNow(),
            clock);

        Assert.True(afterTerminal.IsSuccess);
        Assert.Equal(TrackingUpdateOutcome.IgnoredOutOfOrder, afterTerminal.Value);
        Assert.Equal(ShipmentStatus.DeliveryFailed, shipment.Status);
        Assert.Empty(shipment.DomainEvents);
    }

    [Fact]
    public void CreateReturn_AndReceiveReturn_AdvancesForwardOnlyAndRejectsOutboundStatuses()
    {
        FakeTimeProvider clock = new(BaseTime);
        TrackingNumber tracking = TrackingNumber.Create("ARAMEX", "RET-778899").Value;

        Result<Shipment> created = Shipment.CreateReturn(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            tracking,
            clock);

        Assert.True(created.IsSuccess);
        Shipment shipment = created.Value;
        Assert.Equal(ShipmentStatus.ReturnCreated, shipment.Status);
        Assert.Single(shipment.DomainEvents.OfType<ReturnShipmentCreatedDomainEvent>());

        Result<TrackingUpdateOutcome> mismatched = shipment.RecordTrackingUpdate(
            "evt-wrong-dir",
            ShipmentStatus.Delivered,
            null,
            null,
            BaseTime.AddHours(1),
            clock);
        Assert.True(mismatched.IsFailure);
        Assert.Equal(ShipmentErrors.StatusDirectionMismatch.Code, mismatched.Error.Code);

        shipment.ClearDomainEvents();
        Result<TrackingUpdateOutcome> received = shipment.MarkReturnReceived(
            "evt-ret-rcv",
            "Warehouse 1",
            "Scanned at dock",
            BaseTime.AddHours(3),
            clock);

        Assert.True(received.IsSuccess);
        Assert.Equal(TrackingUpdateOutcome.Applied, received.Value);
        Assert.Equal(ShipmentStatus.ReturnReceived, shipment.Status);
        Assert.Single(shipment.DomainEvents.OfType<ReturnReceivedDomainEvent>());
    }

    [Fact]
    public void RecordTrackingUpdate_WithBlankExternalEventId_FailsWithValidationError()
    {
        FakeTimeProvider clock = new(BaseTime);
        Shipment shipment = CreateValidOutboundShipment(clock);

        Result<TrackingUpdateOutcome> result = shipment.MarkInTransit("   ", null, null, BaseTime, clock);

        Assert.True(result.IsFailure);
        Assert.Equal(ShipmentErrors.InvalidTrackingEventId.Code, result.Error.Code);
    }

    private static Shipment CreateValidOutboundShipment(FakeTimeProvider clock)
    {
        TrackingNumber tracking = TrackingNumber.Create("BOSTA", "BST-123456").Value;
        return Shipment.CreateOutbound(
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            tracking,
            clock).Value;
    }
}
