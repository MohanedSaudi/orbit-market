namespace Orbit.Modules.Ordering.Domain.Checkout;

internal static class CheckoutPolicy
{
    public static readonly TimeSpan DefaultReservationTtl = TimeSpan.FromMinutes(10);

    public static bool RequiresStockRelease(OrderGroup orderGroup)
    {
        ArgumentNullException.ThrowIfNull(orderGroup);
        return orderGroup.StockReservedAt.HasValue && !orderGroup.StockReleasedAt.HasValue;
    }

    public static bool RequiresCouponReversion(OrderGroup orderGroup)
    {
        ArgumentNullException.ThrowIfNull(orderGroup);
        return !string.IsNullOrEmpty(orderGroup.CouponCode) && !orderGroup.CouponRevertedAt.HasValue;
    }

    public static bool RequiresPaymentVoid(OrderGroup orderGroup)
    {
        ArgumentNullException.ThrowIfNull(orderGroup);
        return orderGroup.PaymentIntentId.HasValue && !orderGroup.PaymentVoidedAt.HasValue;
    }

    public static bool IsCompensationComplete(OrderGroup orderGroup)
    {
        ArgumentNullException.ThrowIfNull(orderGroup);
        return !RequiresStockRelease(orderGroup)
            && !RequiresCouponReversion(orderGroup)
            && !RequiresPaymentVoid(orderGroup);
    }
}
