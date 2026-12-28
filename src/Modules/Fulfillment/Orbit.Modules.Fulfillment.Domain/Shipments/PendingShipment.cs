using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Domain.Shipments;

internal sealed class PendingShipment : Entity<PendingShipmentId>
{
    private PendingShipment()
    {
        ShippingAddress = null!;
    }

    private PendingShipment(
        PendingShipmentId id,
        Guid subOrderId,
        Guid orderGroupId,
        Guid buyerId,
        Guid storeId,
        ShippingAddress shippingAddress,
        Guid sourceEventId,
        long sourceAggregateVersion,
        DateTimeOffset confirmedAt,
        DateTimeOffset materializedAt)
        : base(id)
    {
        SubOrderId = subOrderId;
        OrderGroupId = orderGroupId;
        BuyerId = buyerId;
        StoreId = storeId;
        ShippingAddress = shippingAddress;
        SourceEventId = sourceEventId;
        SourceAggregateVersion = sourceAggregateVersion;
        ConfirmedAt = confirmedAt.ToUniversalTime();
        MaterializedAt = materializedAt.ToUniversalTime();
    }

    public Guid SubOrderId { get; private set; }

    public Guid OrderGroupId { get; private set; }

    public Guid BuyerId { get; private set; }

    public Guid StoreId { get; private set; }

    public ShippingAddress ShippingAddress { get; private set; }

    public Guid SourceEventId { get; private set; }

    public long SourceAggregateVersion { get; private set; }

    public DateTimeOffset ConfirmedAt { get; private set; }

    public DateTimeOffset MaterializedAt { get; private set; }

    public ShipmentId? BookedShipmentId { get; private set; }

    public DateTimeOffset? BookedAt { get; private set; }

    public static Result<PendingShipment> Materialize(
        Guid subOrderId,
        Guid orderGroupId,
        Guid buyerId,
        Guid storeId,
        ShippingAddress shippingAddress,
        Guid sourceEventId,
        long sourceAggregateVersion,
        DateTimeOffset confirmedAt,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(shippingAddress);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (subOrderId == Guid.Empty)
        {
            return ShipmentErrors.InvalidSubOrderId;
        }

        if (orderGroupId == Guid.Empty)
        {
            return ShipmentErrors.InvalidOrderGroupId;
        }

        if (buyerId == Guid.Empty)
        {
            return ShipmentErrors.InvalidBuyerId;
        }

        if (storeId == Guid.Empty)
        {
            return ShipmentErrors.InvalidStoreId;
        }

        if (sourceEventId == Guid.Empty)
        {
            return ShipmentErrors.InvalidSourceEventId;
        }

        return Result.Success(new PendingShipment(
            PendingShipmentId.New(timeProvider),
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            shippingAddress,
            sourceEventId,
            sourceAggregateVersion,
            confirmedAt,
            timeProvider.GetUtcNow()));
    }

    public Result MarkBooked(ShipmentId shipmentId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(shipmentId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (BookedShipmentId is not null)
        {
            return ShipmentErrors.PendingShipmentAlreadyBooked;
        }

        BookedShipmentId = shipmentId;
        BookedAt = timeProvider.GetUtcNow();
        return Result.Success();
    }

    public void AnonymizeShippingAddress() =>
        ShippingAddress = ShippingAddress.Anonymized(ShippingAddress.CountryCode);
}
