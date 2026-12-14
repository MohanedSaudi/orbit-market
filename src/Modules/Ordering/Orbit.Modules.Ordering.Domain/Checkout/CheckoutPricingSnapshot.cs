namespace Orbit.Modules.Ordering.Domain.Checkout;

internal sealed record CheckoutSnapshotLine(
    Guid SkuId,
    Guid StoreId,
    string SkuCode,
    int Quantity,
    long UnitPriceMinorUnits,
    long GrossAmountMinorUnits,
    long DiscountAmountMinorUnits,
    long NetAmountMinorUnits,
    decimal TaxRate,
    long TaxAmountMinorUnits,
    decimal CommissionRate,
    string CurrencyCode,
    long MinItemCommissionFeeMinorUnits = 0);

internal sealed record CheckoutVendorShipping(
    Guid StoreId,
    long ShippingAmountMinorUnits,
    string CurrencyCode);

internal sealed record CheckoutAppliedPromotion(
    Guid PromotionId,
    Guid StoreId,
    string Name,
    long DiscountAmountMinorUnits,
    string CurrencyCode);

internal sealed record CheckoutPricingSnapshot(
    DateTimeOffset PricedAt,
    string CurrencyCode,
    IReadOnlyList<CheckoutSnapshotLine> Lines,
    IReadOnlyList<CheckoutVendorShipping> VendorShippings,
    Guid? AppliedCouponId = null,
    string? AppliedCouponCode = null,
    long AppliedCouponDiscountMinorUnits = 0,
    IReadOnlyList<CheckoutAppliedPromotion>? AppliedPromotions = null)
{
    public long GetShippingFeeMinorUnits(Guid storeId)
    {
        for (int i = 0; i < VendorShippings.Count; i++)
        {
            if (VendorShippings[i].StoreId == storeId)
            {
                return VendorShippings[i].ShippingAmountMinorUnits;
            }
        }

        return 0;
    }
}
