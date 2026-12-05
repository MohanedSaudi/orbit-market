using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Domain.Shipments;

namespace Orbit.Modules.Fulfillment.Domain.Tests;

public sealed class PendingShipmentTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Materialize_WithValidSnapshot_SucceedsAndCanBeBookedOnce()
    {
        FakeTimeProvider clock = new(BaseTime);
        ShippingAddress address = ShippingAddress.Create(
            "Mona Hassan",
            "+201001234567",
            "12 Tahrir St",
            "Apt 4",
            "Cairo",
            "EG-C",
            "11511",
            "eg").Value;

        Guid subOrderId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid sourceEventId = Guid.CreateVersion7(BaseTime);

        Result<PendingShipment> result = PendingShipment.Materialize(
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            address,
            sourceEventId,
            sourceAggregateVersion: 3,
            confirmedAt: BaseTime.AddMinutes(-2),
            timeProvider: clock);

        Assert.True(result.IsSuccess);
        PendingShipment pending = result.Value;
        Assert.Equal(subOrderId, pending.SubOrderId);
        Assert.Equal(storeId, pending.StoreId);
        Assert.Equal("EG", pending.ShippingAddress.CountryCode);
        Assert.Equal(3, pending.SourceAggregateVersion);
        Assert.Null(pending.BookedShipmentId);

        ShipmentId shipmentId = ShipmentId.New(clock);
        clock.Advance(TimeSpan.FromMinutes(10));
        Result firstBook = pending.MarkBooked(shipmentId, clock);
        Assert.True(firstBook.IsSuccess);
        Assert.Equal(shipmentId, pending.BookedShipmentId);
        Assert.Equal(clock.GetUtcNow(), pending.BookedAt);

        Result secondBook = pending.MarkBooked(ShipmentId.New(clock), clock);
        Assert.True(secondBook.IsFailure);
        Assert.Equal(ShipmentErrors.PendingShipmentAlreadyBooked.Code, secondBook.Error.Code);
    }

    [Fact]
    public void Materialize_WithEmptySubOrderId_FailsWithValidationError()
    {
        FakeTimeProvider clock = new(BaseTime);
        ShippingAddress address = ShippingAddress.Create(
            "Mona Hassan",
            "+201001234567",
            "12 Tahrir St",
            null,
            "Cairo",
            "EG-C").Value;

        Result<PendingShipment> result = PendingShipment.Materialize(
            Guid.Empty,
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            address,
            Guid.CreateVersion7(BaseTime),
            sourceAggregateVersion: 1,
            confirmedAt: BaseTime,
            timeProvider: clock);

        Assert.True(result.IsFailure);
        Assert.Equal(ShipmentErrors.InvalidSubOrderId.Code, result.Error.Code);
    }
}
