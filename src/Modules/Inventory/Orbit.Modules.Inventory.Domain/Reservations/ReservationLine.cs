using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Domain.Reservations;

internal sealed class ReservationLine : Entity<ReservationLineId>
{
    private ReservationLine()
    {
        ReservationId = null!;
        StockItemId = null!;
        SkuId = null!;
        Quantity = Quantity.Zero;
    }

    private ReservationLine(
        ReservationLineId id,
        ReservationId reservationId,
        StockItemId stockItemId,
        SkuId skuId,
        Quantity quantity)
        : base(id)
    {
        ReservationId = reservationId;
        StockItemId = stockItemId;
        SkuId = skuId;
        Quantity = quantity;
    }

    public ReservationId ReservationId { get; private set; }

    public StockItemId StockItemId { get; private set; }

    public SkuId SkuId { get; private set; }

    public Quantity Quantity { get; private set; }

    internal static ReservationLine Create(
        ReservationId reservationId,
        StockItemId stockItemId,
        SkuId skuId,
        Quantity quantity,
        TimeProvider timeProvider) =>
        new(
            ReservationLineId.New(timeProvider),
            reservationId,
            stockItemId,
            skuId,
            quantity);
}
