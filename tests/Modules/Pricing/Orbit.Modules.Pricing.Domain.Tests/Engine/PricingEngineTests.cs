using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Domain.Tests.Engine;

public sealed class PricingEngineTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PriceCart_SingleVendorVatInclusive14Percent_CalculatesLineTotalsVatAndFlatShipping()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));
        PriceList list = CreatePricedList(storeId, 5000, clock, (skuId, "SKU-A", 11400, 0.14m));

        PricingPolicy policy = PricingPolicy.Create(defaultTaxRate: 0.14m, defaultCommissionRate: 0.10m).Value;
        Result<PriceSnapshot> result = PricingEngine.PriceCart(
            [new CartLineInput(skuId, 2)],
            [list],
            policy,
            clock);

        Assert.True(result.IsSuccess);
        PriceSnapshot snapshot = result.Value;
        Assert.Equal(BaseTime, snapshot.PricedAt);
        Assert.Equal(Currency.Egp, snapshot.Currency);
        Assert.Equal(22800, snapshot.TotalGross.MinorUnits);
        Assert.Equal(0, snapshot.TotalDiscount.MinorUnits);
        Assert.Equal(22800, snapshot.TotalNet.MinorUnits);
        Assert.Equal(2800, snapshot.TotalTax.MinorUnits);
        Assert.Equal(5000, snapshot.TotalShipping.MinorUnits);
        Assert.Equal(27800, snapshot.GrandTotal.MinorUnits);

        PriceSnapshotLine line = Assert.Single(snapshot.Lines);
        Assert.Equal(0.14m, line.TaxRate);
        Assert.Equal(2800, line.TaxAmount.MinorUnits);
        Assert.Equal(0.10m, line.CommissionRate);

        VendorShippingLine shipping = Assert.Single(snapshot.VendorShippings);
        Assert.Equal(storeId, shipping.StoreId);
        Assert.Equal(5000, shipping.ShippingAmount.MinorUnits);
    }

    [Fact]
    public void PriceCart_MultiVendorWithMultipleSkusPerStore_ChargesFlatShippingOncePerVendor()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeA = Guid.CreateVersion7(BaseTime);
        Guid storeB = Guid.CreateVersion7(BaseTime);
        SkuId skuA1 = SkuId.From(Guid.CreateVersion7(BaseTime));
        SkuId skuA2 = SkuId.From(Guid.CreateVersion7(BaseTime));
        SkuId skuB1 = SkuId.From(Guid.CreateVersion7(BaseTime));

        PriceList listA = CreatePricedList(
            storeA,
            5000,
            clock,
            (skuA1, "A-1", 10000, 0.14m),
            (skuA2, "A-2", 20000, 0.00m));
        PriceList listB = CreatePricedList(
            storeB,
            7500,
            clock,
            (skuB1, "B-1", 11400, 0.14m));

        PricingPolicy policy = PricingPolicy.Create(defaultTaxRate: 0.14m, defaultCommissionRate: 0.10m).Value;
        Result<PriceSnapshot> result = PricingEngine.PriceCart(
            [
                new CartLineInput(skuA1, 1),
                new CartLineInput(skuA2, 1),
                new CartLineInput(skuB1, 1),
            ],
            [listA, listB],
            policy,
            clock);

        Assert.True(result.IsSuccess);
        PriceSnapshot snapshot = result.Value;

        // A-1: 100.00 EGP @ 14% => 10000 * 0.14 / 1.14 = 1228.07 => 1228 piastres
        // A-2: 200.00 EGP @ 0% (exempt) => 0 piastres
        // B-1: 114.00 EGP @ 14% => 1400 piastres
        Assert.Equal(41400, snapshot.TotalNet.MinorUnits);
        Assert.Equal(2628, snapshot.TotalTax.MinorUnits);
        Assert.Equal(2, snapshot.VendorShippings.Count);
        Assert.Equal(12500, snapshot.TotalShipping.MinorUnits);
        Assert.Equal(53900, snapshot.GrandTotal.MinorUnits);
    }

    [Fact]
    public void PriceCart_WithUnpricedOrMissingOrInvalidLines_ReturnsExpectedErrors()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId unpricedSku = SkuId.From(Guid.CreateVersion7(BaseTime));
        SkuId missingSku = SkuId.From(Guid.CreateVersion7(BaseTime));
        PriceList list = PriceList.CreateDefault(storeId, Money.FromMinorUnits(5000, Currency.Egp).Value, clock).Value;
        list.EnsureDefaultEntry(unpricedSku, Guid.CreateVersion7(BaseTime), "SKU-UNPRICED", 0.14m, clock);
        PricingPolicy policy = PricingPolicy.Create(defaultTaxRate: 0.14m, defaultCommissionRate: 0.10m).Value;

        Assert.Equal(
            PriceErrors.EmptyCart.Code,
            PricingEngine.PriceCart([], [list], policy, clock).Error.Code);
        Assert.Equal(
            PriceErrors.InvalidQuantity.Code,
            PricingEngine.PriceCart([new CartLineInput(unpricedSku, 0)], [list], policy, clock).Error.Code);
        Assert.Equal(
            PriceErrors.DuplicateSkuInCart.Code,
            PricingEngine.PriceCart([new CartLineInput(unpricedSku, 1), new CartLineInput(unpricedSku, 2)], [list], policy, clock).Error.Code);
        Assert.Equal(
            PriceErrors.SkuNotFound.Code,
            PricingEngine.PriceCart([new CartLineInput(missingSku, 1)], [list], policy, clock).Error.Code);
        Assert.Equal(
            PriceErrors.SkuNotPriced.Code,
            PricingEngine.PriceCart([new CartLineInput(unpricedSku, 1)], [list], policy, clock).Error.Code);
    }

    private static PriceList CreatePricedList(
        Guid storeId,
        long flatShippingMinorUnits,
        TimeProvider clock,
        params (SkuId SkuId, string SkuCode, long PriceMinorUnits, decimal TaxRate)[] items)
    {
        PriceList list = PriceList.CreateDefault(
            storeId,
            Money.FromMinorUnits(flatShippingMinorUnits, Currency.Egp).Value,
            clock).Value;
        Guid categoryId = Guid.CreateVersion7(BaseTime);

        foreach ((SkuId skuId, string skuCode, long priceMinorUnits, decimal taxRate) in items)
        {
            list.EnsureDefaultEntry(skuId, categoryId, skuCode, taxRate, clock);
            list.SetPrice(skuId, Money.FromMinorUnits(priceMinorUnits, Currency.Egp).Value, null, clock);
        }

        list.ClearDomainEvents();
        return list;
    }
}
