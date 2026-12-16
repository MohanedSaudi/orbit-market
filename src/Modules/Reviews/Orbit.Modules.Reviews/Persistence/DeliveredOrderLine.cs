namespace Orbit.Modules.Reviews.Persistence;

internal sealed class DeliveredOrderLine
{
    private DeliveredOrderLine(
        Guid orderLineId,
        Guid subOrderId,
        Guid buyerId,
        Guid productId,
        Guid variantId,
        Guid storeId,
        DateTimeOffset deliveredAtUtc,
        DateTimeOffset recordedAtUtc)
    {
        OrderLineId = orderLineId;
        SubOrderId = subOrderId;
        BuyerId = buyerId;
        ProductId = productId;
        VariantId = variantId;
        StoreId = storeId;
        DeliveredAtUtc = deliveredAtUtc.ToUniversalTime();
        RecordedAtUtc = recordedAtUtc.ToUniversalTime();
    }

    private DeliveredOrderLine()
    {
    }

    public Guid OrderLineId { get; private set; }

    public Guid SubOrderId { get; private set; }

    public Guid? BuyerId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid VariantId { get; private set; }

    public Guid StoreId { get; private set; }

    public DateTimeOffset DeliveredAtUtc { get; private set; }

    public DateTimeOffset RecordedAtUtc { get; private set; }

    public static DeliveredOrderLine Create(
        Guid orderLineId,
        Guid subOrderId,
        Guid buyerId,
        Guid productId,
        Guid variantId,
        Guid storeId,
        DateTimeOffset deliveredAtUtc,
        DateTimeOffset recordedAtUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(orderLineId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(subOrderId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(buyerId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(variantId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(storeId, Guid.Empty);

        return new DeliveredOrderLine(
            orderLineId,
            subOrderId,
            buyerId,
            productId,
            variantId,
            storeId,
            deliveredAtUtc,
            recordedAtUtc);
    }

    public void RefreshDelivery(Guid productId, DateTimeOffset deliveredAtUtc, DateTimeOffset recordedAtUtc)
    {
        if (productId != Guid.Empty)
        {
            ProductId = productId;
        }

        DeliveredAtUtc = deliveredAtUtc.ToUniversalTime();
        RecordedAtUtc = recordedAtUtc.ToUniversalTime();
    }

    public void ClearBuyerReference()
    {
        BuyerId = null;
    }
}
