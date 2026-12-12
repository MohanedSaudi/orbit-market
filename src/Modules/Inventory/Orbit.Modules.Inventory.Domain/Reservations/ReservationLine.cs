using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.FlashSales;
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
        Quantity quantity,
        FlashSaleRuleId? flashSaleRuleId,
        FlashSaleBucketId? flashSaleBucketId)
        : base(id)
    {
        ReservationId = reservationId;
        StockItemId = stockItemId;
        SkuId = skuId;
        Quantity = quantity;
        FlashSaleRuleId = flashSaleRuleId;
        FlashSaleBucketId = flashSaleBucketId;
    }

    public ReservationId ReservationId { get; private set; }

    public StockItemId StockItemId { get; private set; }

    public SkuId SkuId { get; private set; }

    public Quantity Quantity { get; private set; }

    public FlashSaleRuleId? FlashSaleRuleId { get; private set; }

    public FlashSaleBucketId? FlashSaleBucketId { get; private set; }

    internal static ReservationLine Create(
        ReservationId reservationId,
        StockItemId stockItemId,
        SkuId skuId,
        Quantity quantity,
        TimeProvider timeProvider,
        FlashSaleRuleId? flashSaleRuleId = null,
        FlashSaleBucketId? flashSaleBucketId = null) =>
        new(
            ReservationLineId.New(timeProvider),
            reservationId,
            stockItemId,
            skuId,
            quantity,
            flashSaleRuleId,
            flashSaleBucketId);
}
