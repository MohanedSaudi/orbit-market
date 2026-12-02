using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Orders;

internal sealed record OrderLineInput(
    Guid StoreId,
    Guid SkuId,
    string SkuCode,
    Quantity Quantity,
    PriceSnapshot PriceSnapshot);

internal sealed class OrderLine : Entity<OrderLineId>
{
    private OrderLine(
        OrderLineId id,
        SubOrderId subOrderId,
        Guid skuId,
        string skuCode,
        Quantity quantity,
        PriceSnapshot priceSnapshot)
        : base(id)
    {
        SubOrderId = subOrderId;
        SkuId = skuId;
        SkuCode = skuCode;
        Quantity = quantity;
        PriceSnapshot = priceSnapshot;
    }

    private OrderLine()
    {
        SubOrderId = null!;
        SkuCode = string.Empty;
        Quantity = Quantity.Zero;
        PriceSnapshot = null!;
    }

    public SubOrderId SubOrderId { get; private set; }

    public Guid SkuId { get; private set; }

    public string SkuCode { get; private set; }

    public Quantity Quantity { get; private set; }

    public PriceSnapshot PriceSnapshot { get; private set; }

    public bool IsCancelled { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    public Money LineTotal => PriceSnapshot.NetAmount;

    public Money ActiveTotal => IsCancelled ? Money.Zero(PriceSnapshot.Currency) : PriceSnapshot.NetAmount;

    internal static OrderLine Create(
        SubOrderId subOrderId,
        Guid skuId,
        string skuCode,
        Quantity quantity,
        PriceSnapshot priceSnapshot,
        TimeProvider timeProvider) =>
        new(OrderLineId.New(timeProvider), subOrderId, skuId, skuCode, quantity, priceSnapshot);

    internal void Cancel(string reason, DateTimeOffset now)
    {
        IsCancelled = true;
        CancelledAt = now;
        CancellationReason = reason;
    }
}
