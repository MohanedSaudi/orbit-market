using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Fulfillment.Application.IntegrationEventHandlers;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;

namespace Orbit.Modules.Fulfillment.Application.Tests.Shipments;

public sealed class PdplErasureCompletenessTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OnUserAnonymized_ScrubsRecipientPiiOnTerminalShipments_AndPreservesInFlightShipments()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeClock clock = new(BaseTime);
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();

        InMemoryPendingRepo pendingRepo = new();
        InMemoryShipmentRepo shipmentRepo = new();

        // 1. Terminal shipment (Delivered)
        PendingShipment deliveredPending = CreatePending(buyerId, storeId, clock);
        Shipment deliveredShipment = Shipment.CreateOutbound(
            deliveredPending.SubOrderId, storeId, TrackingNumber.Create("BOSTA", "TRK-DEL-1").Value, clock).Value;
        Assert.True(deliveredShipment.MarkDelivered("evt-del", "Cairo", "Delivered", BaseTime.AddHours(2), clock).IsSuccess);
        Assert.True(deliveredPending.MarkBooked(deliveredShipment.Id, clock).IsSuccess);
        await pendingRepo.AddAsync(deliveredPending, ct);
        await shipmentRepo.AddAsync(deliveredShipment, ct);

        // 2. In-flight shipment (InTransit) — must keep address until terminal
        PendingShipment inFlightPending = CreatePending(buyerId, storeId, clock);
        Shipment inFlightShipment = Shipment.CreateOutbound(
            inFlightPending.SubOrderId, storeId, TrackingNumber.Create("BOSTA", "TRK-ACT-2").Value, clock).Value;
        Assert.True(inFlightShipment.MarkInTransit("evt-tr", "Cairo Hub", "In transit", BaseTime.AddHours(1), clock).IsSuccess);
        Assert.True(inFlightPending.MarkBooked(inFlightShipment.Id, clock).IsSuccess);
        await pendingRepo.AddAsync(inFlightPending, ct);
        await shipmentRepo.AddAsync(inFlightShipment, ct);

        OnUserAnonymizedHandler handler = new(pendingRepo, shipmentRepo, NullLogger<OnUserAnonymizedHandler>.Instance);
        UserAnonymizedIntegrationEvent evt = new(Guid.CreateVersion7(), BaseTime.AddDays(30), buyerId);

        await handler.HandleAsync(
            new ConsumeContext<UserAnonymizedIntegrationEvent>(evt, evt.EventId, "identity.user-anonymized", 1, evt.OccurredAt, buyerId.ToString("D"), 1, null, null, null, 1, 0),
            ct);

        Assert.Equal("ANONYMIZED", deliveredPending.ShippingAddress.RecipientName);
        Assert.Equal("ANONYMIZED", deliveredPending.ShippingAddress.Phone);
        Assert.Equal("ANONYMIZED", deliveredPending.ShippingAddress.Line1);
        Assert.Null(deliveredPending.ShippingAddress.Line2);
        Assert.Equal("EG", deliveredPending.ShippingAddress.CountryCode);

        Assert.Equal("Salma Karim", inFlightPending.ShippingAddress.RecipientName);
        Assert.Equal("+201012345678", inFlightPending.ShippingAddress.Phone);
    }

    private static PendingShipment CreatePending(Guid buyerId, Guid storeId, TimeProvider clock) =>
        PendingShipment.Materialize(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            buyerId,
            storeId,
            ShippingAddress.Create("Salma Karim", "+201012345678", "14 Zamalek St", "Apt 5", "Cairo", "EG-C", "11211", "EG").Value,
            Guid.CreateVersion7(),
            1,
            BaseTime,
            clock).Value;

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class InMemoryPendingRepo : IPendingShipmentRepository
    {
        private readonly List<PendingShipment> _items = [];

        public Task<PendingShipment?> GetBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken)
            => Task.FromResult(_items.SingleOrDefault(p => p.SubOrderId == subOrderId));

        public Task<IReadOnlyList<PendingShipment>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<PendingShipment>>([.. _items.Where(p => p.BuyerId == buyerId)]);

        public Task AddAsync(PendingShipment pendingShipment, CancellationToken cancellationToken)
        {
            _items.Add(pendingShipment);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryShipmentRepo : IShipmentRepository
    {
        private readonly List<Shipment> _items = [];

        public Task<Shipment?> GetByIdAsync(ShipmentId id, CancellationToken cancellationToken)
            => Task.FromResult(_items.SingleOrDefault(s => s.Id == id));

        public Task<Shipment?> GetBySubOrderIdAsync(Guid subOrderId, ShipmentDirection direction, CancellationToken cancellationToken)
            => Task.FromResult(_items.SingleOrDefault(s => s.SubOrderId == subOrderId && s.Direction == direction));

        public Task<Shipment?> GetByTrackingNumberAsync(TrackingNumber trackingNumber, CancellationToken cancellationToken)
            => Task.FromResult(_items.SingleOrDefault(s => s.TrackingNumber == trackingNumber));

        public Task AddAsync(Shipment shipment, CancellationToken cancellationToken)
        {
            _items.Add(shipment);
            return Task.CompletedTask;
        }
    }
}
