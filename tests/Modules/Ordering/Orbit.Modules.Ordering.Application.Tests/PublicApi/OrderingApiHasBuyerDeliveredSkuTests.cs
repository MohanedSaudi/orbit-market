using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.PublicApi;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Application.Tests.PublicApi;

public sealed class OrderingApiHasBuyerDeliveredSkuTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HasBuyerDeliveredSkuAsync_ReturnsTrue_OnlyForNonCancelledLineOnDeliveredOrCompletedSubOrder()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(BaseTime);
        FakeSubOrderRepository repo = new();
        Guid buyerId = Guid.CreateVersion7();
        Guid otherBuyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid deliveredSku = Guid.CreateVersion7();
        Guid cancelledSku = Guid.CreateVersion7();
        Guid completedSku = Guid.CreateVersion7();
        Guid shippedSku = Guid.CreateVersion7();

        SubOrder delivered = PlaceWithSkus(buyerId, storeId, clock, deliveredSku, cancelledSku);
        Assert.True(delivered.CancelLine(delivered.Lines[1].Id, "Out of stock", clock).IsSuccess);
        AdvanceToDelivered(delivered, clock);
        repo.Items.Add(delivered);

        SubOrder completed = PlaceWithSkus(buyerId, storeId, clock, completedSku);
        AdvanceToDelivered(completed, clock);
        clock.Advance(TimeSpan.FromDays(15));
        Assert.True(completed.CloseReturnWindow(clock).IsSuccess);
        repo.Items.Add(completed);

        SubOrder shipped = PlaceWithSkus(buyerId, storeId, clock, shippedSku);
        Assert.True(shipped.Confirm(clock).IsSuccess);
        Assert.True(shipped.Pack(clock).IsSuccess);
        Assert.True(shipped.MarkShipped(Guid.CreateVersion7(), clock).IsSuccess);
        repo.Items.Add(shipped);

        OrderingApi api = new(repo);

        Assert.True(await api.HasBuyerDeliveredSkuAsync(buyerId, deliveredSku, ct));
        Assert.True(await api.HasBuyerDeliveredSkuAsync(buyerId, completedSku, ct));
        Assert.False(await api.HasBuyerDeliveredSkuAsync(buyerId, cancelledSku, ct));
        Assert.False(await api.HasBuyerDeliveredSkuAsync(buyerId, shippedSku, ct));
        Assert.False(await api.HasBuyerDeliveredSkuAsync(otherBuyerId, deliveredSku, ct));
        Assert.False(await api.HasBuyerDeliveredSkuAsync(Guid.Empty, deliveredSku, ct));
        Assert.False(await api.HasBuyerDeliveredSkuAsync(buyerId, Guid.Empty, ct));
    }

    private static SubOrder PlaceWithSkus(Guid buyerId, Guid storeId, TimeProvider clock, params Guid[] skuIds)
    {
        Address address = Address.Create("Nadia", "+201012345678", "12 Nile St", null, "Cairo", "EG-C").Value;
        OrderLineInput[] lines =
        [
            .. skuIds.Select((skuId, i) => new OrderLineInput(
                storeId,
                skuId,
                $"SKU-{i}",
                Quantity.CreatePositive(1).Value,
                PriceSnapshot.Create(
                    Money.FromMinorUnits(10_000, Currency.Egp).Value,
                    Quantity.CreatePositive(1).Value,
                    Money.Zero(Currency.Egp),
                    0.14m,
                    Money.FromMinorUnits(1_228, Currency.Egp).Value,
                    0.10m,
                    clock.GetUtcNow()).Value)),
        ];
        return SubOrder.Place(OrderGroupId.New(clock), buyerId, storeId, address, Money.FromMinorUnits(2_000, Currency.Egp).Value, lines, clock).Value;
    }

    private static void AdvanceToDelivered(SubOrder subOrder, TimeProvider clock)
    {
        Assert.True(subOrder.Confirm(clock).IsSuccess);
        Assert.True(subOrder.Pack(clock).IsSuccess);
        Assert.True(subOrder.MarkShipped(Guid.CreateVersion7(), clock).IsSuccess);
        Assert.True(subOrder.MarkDelivered(clock).IsSuccess);
    }
}
