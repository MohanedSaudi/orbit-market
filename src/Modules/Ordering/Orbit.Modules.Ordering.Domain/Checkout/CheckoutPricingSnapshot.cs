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
    string CurrencyCode);

internal sealed record CheckoutVendorShipping(
    Guid StoreId,
    long ShippingAmountMinorUnits,
    string CurrencyCode);

internal sealed record CheckoutPricingSnapshot(
    DateTimeOffset PricedAt,
    string CurrencyCode,
    IReadOnlyList<CheckoutSnapshotLine> Lines,
    IReadOnlyList<CheckoutVendorShipping> VendorShippings)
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
