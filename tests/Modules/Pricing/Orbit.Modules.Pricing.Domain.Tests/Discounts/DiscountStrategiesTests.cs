using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Tests.Discounts;

public sealed class DiscountStrategiesTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Bogo_WithTwoOrFourIdenticalItems_MakesCheapestOneOrTwoFree()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId sku = NewSku();
        BuyXGetYDiscount bogo = BuyXGetYDiscount.BuyOneGetOneFree(storeId).Value;

        DiscountOutcome twoItems = bogo.Calculate(Context(Line(sku, storeId, 500, 2))).Value;
        Assert.Equal(Egp(500), twoItems.TotalGoodsDiscount);
        Assert.Equal(DiscountFunding.Vendor, twoItems.Funding);
        Assert.Equal(Egp(500), AllocationFor(twoItems, sku));

        DiscountOutcome fourItems = bogo.Calculate(Context(Line(sku, storeId, 500, 4))).Value;
        Assert.Equal(Egp(1000), fourItems.TotalGoodsDiscount);

        DiscountOutcome threeItems = bogo.Calculate(Context(Line(sku, storeId, 500, 3))).Value;
        Assert.Equal(Egp(500), threeItems.TotalGoodsDiscount);
    }

    [Fact]
    public void Bogo_WithDistinctPricedLines_AllocatesDiscountToCheaperLineAndIgnoresOtherVendors()
    {
        Guid storeA = Guid.CreateVersion7(BaseTime);
        Guid storeB = Guid.CreateVersion7(BaseTime);
        SkuId expensive = NewSku();
        SkuId cheap = NewSku();
        SkuId otherVendorSku = NewSku();

        BuyXGetYDiscount bogo = BuyXGetYDiscount.BuyOneGetOneFree(storeA).Value;
        PricingContext ctx = Context(
            Line(expensive, storeA, 500, 1),
            Line(cheap, storeA, 300, 1),
            Line(otherVendorSku, storeB, 100, 2));

        DiscountOutcome outcome = bogo.Calculate(ctx).Value;

        Assert.Equal(Egp(300), outcome.TotalGoodsDiscount);
        Assert.Equal(Money.Zero(Currency.Egp), AllocationFor(outcome, expensive));
        Assert.Equal(Egp(300), AllocationFor(outcome, cheap));
        Assert.Equal(Money.Zero(Currency.Egp), AllocationFor(outcome, otherVendorSku));
    }

    [Fact]
    public void SecondAtHalfPrice_WithTwoShirtsAt500_ProducesTotal750AndDiscountsSecondLine()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId shirt1 = NewSku();
        SkuId shirt2 = NewSku();
        BuyXGetYDiscount promo = BuyXGetYDiscount.SecondAtHalfPrice(storeId).Value;

        // Single line qty 2: gross 1000 - discount 250 = net 750
        DiscountOutcome singleLine = promo.Calculate(Context(Line(shirt1, storeId, 500, 2))).Value;
        Assert.Equal(Egp(250), singleLine.TotalGoodsDiscount);
        Assert.Equal(Egp(750), Egp(1000).Subtract(singleLine.TotalGoodsDiscount).Value);

        // Two distinct shirt lines at 500 each: line 1 pays 500, line 2 pays 250
        DiscountOutcome twoLines = promo.Calculate(
            Context(Line(shirt1, storeId, 500, 1), Line(shirt2, storeId, 500, 1))).Value;
        Assert.Equal(Egp(250), twoLines.TotalGoodsDiscount);
        Assert.Equal(Money.Zero(Currency.Egp), AllocationFor(twoLines, shirt1));
        Assert.Equal(Egp(250), AllocationFor(twoLines, shirt2));

        // Same-SKU-only mode does not pair across distinct SKUs
        BuyXGetYDiscount sameSkuPromo = BuyXGetYDiscount.SecondAtHalfPrice(storeId, sameSkuOnly: true).Value;
        DiscountOutcome notPaired = sameSkuPromo.Calculate(
            Context(Line(shirt1, storeId, 500, 1), Line(shirt2, storeId, 500, 1))).Value;
        Assert.Equal(Money.Zero(Currency.Egp), notPaired.TotalGoodsDiscount);
    }

    [Fact]
    public void BuyXGetY_Buy3Get4th30PercentOff_DiscountsCheapestPerGroupOfFour()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId s1 = NewSku();
        SkuId s2 = NewSku();
        SkuId s3 = NewSku();
        SkuId s4 = NewSku();

        BuyXGetYDiscount promo = BuyXGetYDiscount.Create(storeId, buyQuantity: 3, getQuantity: 1, discountPercentage: 30m).Value;
        PricingContext ctx = Context(
            Line(s1, storeId, 400, 1),
            Line(s2, storeId, 300, 1),
            Line(s3, storeId, 200, 1),
            Line(s4, storeId, 100, 1));

        DiscountOutcome outcome = promo.Calculate(ctx).Value;

        Assert.Equal(Egp(30), outcome.TotalGoodsDiscount);
        Assert.Equal(Egp(30), AllocationFor(outcome, s4));
    }

    [Fact]
    public void PercentageDiscount_RespectsPriceFloorAndMaxDiscountCapWithProRataAllocation()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId skuA = NewSku();
        SkuId skuB = NewSku();

        // 20% off with max 200 on 2000 basket -> capped at 200 (100 + 100)
        PercentageDiscount capped = PercentageDiscount.Create(storeId, 20m, maxDiscount: Egp(200)).Value;
        DiscountOutcome cappedOutcome = capped.Calculate(
            Context(Line(skuA, storeId, 1000, 1), Line(skuB, storeId, 1000, 1))).Value;
        Assert.Equal(Egp(200), cappedOutcome.TotalGoodsDiscount);
        Assert.Equal(Egp(100), AllocationFor(cappedOutcome, skuA));
        Assert.Equal(Egp(100), AllocationFor(cappedOutcome, skuB));

        // 50% off on 100 with floor 70 -> max discount is 30
        PercentageDiscount floored = PercentageDiscount.Create(storeId, 50m, priceFloor: Egp(70)).Value;
        DiscountOutcome flooredOutcome = floored.Calculate(Context(Line(skuA, storeId, 100, 2))).Value;
        Assert.Equal(Egp(60), flooredOutcome.TotalGoodsDiscount);
    }

    [Fact]
    public void FixedDiscount_SupportsPerUnitAndPerOrderModesWithFloorAndProRataRemainder()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId s1 = NewSku();
        SkuId s2 = NewSku();
        SkuId s3 = NewSku();

        // PerUnit: 100 off per unit on 150 with floor 80 -> 70 off per unit * 2 = 140
        FixedDiscount perUnit = FixedDiscount.Create(storeId, Egp(100), FixedDiscountMode.PerUnit, priceFloor: Egp(80)).Value;
        DiscountOutcome perUnitOutcome = perUnit.Calculate(Context(Line(s1, storeId, 150, 2))).Value;
        Assert.Equal(Egp(140), perUnitOutcome.TotalGoodsDiscount);

        // PerOrder: 100 EGP across 3 equal lines -> 33.33, 33.33, 33.34 (remainder to last line)
        FixedDiscount perOrder = FixedDiscount.Create(storeId, Egp(100), FixedDiscountMode.PerOrder).Value;
        DiscountOutcome perOrderOutcome = perOrder.Calculate(
            Context(Line(s1, storeId, 200, 1), Line(s2, storeId, 200, 1), Line(s3, storeId, 200, 1))).Value;
        Assert.Equal(10000, perOrderOutcome.TotalGoodsDiscount.MinorUnits);
        Assert.Equal(3333, AllocationFor(perOrderOutcome, s1).MinorUnits);
        Assert.Equal(3333, AllocationFor(perOrderOutcome, s2).MinorUnits);
        Assert.Equal(3334, AllocationFor(perOrderOutcome, s3).MinorUnits);
    }

    [Fact]
    public void MultiBuyDiscount_ThreeFor1000_DiscountsFullGroupsAndLeavesRemainderAtNormalPrice()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId sku = NewSku();
        MultiBuyDiscount promo = MultiBuyDiscount.Create(storeId, requiredQuantity: 3, groupPrice: Egp(1000)).Value;

        // 4 items at 400 (1600): 1 group of 3 for 1000 (discount 200) + 1 at 400 = 1400
        DiscountOutcome fourItems = promo.Calculate(Context(Line(sku, storeId, 400, 4))).Value;
        Assert.Equal(Egp(200), fourItems.TotalGoodsDiscount);

        // 7 items at 400: 2 full groups -> discount 400
        DiscountOutcome sevenItems = promo.Calculate(Context(Line(sku, storeId, 400, 7))).Value;
        Assert.Equal(Egp(400), sevenItems.TotalGoodsDiscount);

        // Never increases price if normal total < group price (3 at 300 = 900 < 1000)
        DiscountOutcome cheaperThanGroup = promo.Calculate(Context(Line(sku, storeId, 300, 3))).Value;
        Assert.Equal(Money.Zero(Currency.Egp), cheaperThanGroup.TotalGoodsDiscount);
    }

    [Fact]
    public void TieredDiscount_AppliesHighestReachedTierToAllUnitsAndRejectsOverlappingTiers()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId sku = NewSku();

        Assert.True(TieredDiscount.Create(storeId, [new(2, 5m), new(2, 10m)]).IsFailure);
        Assert.True(TieredDiscount.Create(storeId, []).IsFailure);

        TieredDiscount tiered = TieredDiscount.Create(
            storeId,
            [new(2, 5m), new(3, 10m), new(5, 15m)]).Value;

        Assert.Equal(Money.Zero(Currency.Egp), tiered.Calculate(Context(Line(sku, storeId, 100, 1))).Value.TotalGoodsDiscount);
        Assert.Equal(Egp(10), tiered.Calculate(Context(Line(sku, storeId, 100, 2))).Value.TotalGoodsDiscount);
        Assert.Equal(Egp(40), tiered.Calculate(Context(Line(sku, storeId, 100, 4))).Value.TotalGoodsDiscount);
        Assert.Equal(Egp(75), tiered.Calculate(Context(Line(sku, storeId, 100, 5))).Value.TotalGoodsDiscount);
    }

    [Fact]
    public void ThresholdDiscount_AppliesPerVendorBasketNeverAcrossVendors()
    {
        Guid storeA = Guid.CreateVersion7(BaseTime);
        Guid storeB = Guid.CreateVersion7(BaseTime);
        SkuId skuA = NewSku();
        SkuId skuB = NewSku();

        ThresholdDiscount promo = ThresholdDiscount.Create(storeA, minimumSubtotal: Egp(1000), discountAmount: Egp(100)).Value;

        // 600 at storeA + 600 at storeB = 1200 total, but storeA only has 600 -> no discount
        DiscountOutcome splitCart = promo.Calculate(
            Context(Line(skuA, storeA, 600, 1), Line(skuB, storeB, 600, 1))).Value;
        Assert.Equal(Money.Zero(Currency.Egp), splitCart.TotalGoodsDiscount);

        // 1000 at storeA -> 100 off
        DiscountOutcome metCart = promo.Calculate(Context(Line(skuA, storeA, 500, 2))).Value;
        Assert.Equal(Egp(100), metCart.TotalGoodsDiscount);
    }

    [Fact]
    public void BundleDiscount_ReplacesComponentPricesAndUsesEachUnitInOneBundleOnly()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId shirt = NewSku();
        SkuId belt = NewSku();

        // Shirt (500) + Belt (300) = 800 normal -> Bundle for 700 (discount 100)
        BundleDiscount bundle = BundleDiscount.Create(
            storeId,
            [new(shirt, 1), new(belt, 1)],
            bundlePrice: Egp(700)).Value;

        // 2 shirts + 1 belt -> only 1 complete bundle (each unit belongs to one bundle only)
        DiscountOutcome oneBundle = bundle.Calculate(
            Context(Line(shirt, storeId, 500, 2), Line(belt, storeId, 300, 1))).Value;
        Assert.Equal(Egp(100), oneBundle.TotalGoodsDiscount);
        Assert.Equal(6250, AllocationFor(oneBundle, shirt).MinorUnits);
        Assert.Equal(3750, AllocationFor(oneBundle, belt).MinorUnits);

        // Missing belt -> 0 discount
        DiscountOutcome incomplete = bundle.Calculate(Context(Line(shirt, storeId, 500, 2))).Value;
        Assert.Equal(Money.Zero(Currency.Egp), incomplete.TotalGoodsDiscount);
    }

    [Fact]
    public void FreeShippingDiscount_SubsidizesVendorShippingWhenThresholdMet()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId sku = NewSku();

        FreeShippingDiscount freeShip = FreeShippingDiscount.Create(storeId, minimumSubtotal: Egp(500)).Value;
        Dictionary<Guid, Money> shipping = new() { [storeId] = Egp(50) };

        DiscountOutcome below = freeShip.Calculate(ContextWithShipping(shipping, Line(sku, storeId, 400, 1))).Value;
        Assert.Equal(Money.Zero(Currency.Egp), below.ShippingDiscount);
        Assert.Empty(below.LineAllocations);

        DiscountOutcome met = freeShip.Calculate(ContextWithShipping(shipping, Line(sku, storeId, 500, 1))).Value;
        Assert.Equal(Egp(50), met.ShippingDiscount);
        Assert.Equal(Egp(50), met.TotalDiscount);
        Assert.Equal(Money.Zero(Currency.Egp), met.TotalGoodsDiscount);
        Assert.Equal(DiscountFunding.Vendor, met.Funding);

        FreeShippingDiscount capped = FreeShippingDiscount.Create(storeId, Egp(500), maxShippingDiscount: Egp(30)).Value;
        DiscountOutcome cappedOutcome = capped.Calculate(ContextWithShipping(shipping, Line(sku, storeId, 600, 1))).Value;
        Assert.Equal(Egp(30), cappedOutcome.ShippingDiscount);
    }

    [Fact]
    public void FirstOrderDiscount_AppliesOnlyForFirstOrderBuyers()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId sku = NewSku();

        FirstOrderDiscount firstOrder = FirstOrderDiscount.Percentage(storeId, 15m).Value;

        PricingContext firstCtx = new(BaseTime, Currency.Egp, [Line(sku, storeId, 1000, 1)], IsFirstOrder: true);
        PricingContext repeatCtx = new(BaseTime, Currency.Egp, [Line(sku, storeId, 1000, 1)], IsFirstOrder: false);

        Assert.Equal(Egp(150), firstOrder.Calculate(firstCtx).Value.TotalGoodsDiscount);
        Assert.Equal(Money.Zero(Currency.Egp), firstOrder.Calculate(repeatCtx).Value.TotalGoodsDiscount);
    }

    [Fact]
    public void Strategies_SupportThreeDecimalKwdAndRejectInvalidConfigurations()
    {
        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId sku = NewSku();
        Money kwdPrice = Money.FromMajorUnits(10.000m, Currency.Kwd).Value;

        PercentageDiscount kwdPromo = PercentageDiscount.Create(storeId, 12.5m).Value;
        PricingContext kwdCtx = new(
            BaseTime,
            Currency.Kwd,
            [new PricingLine(sku, storeId, Guid.CreateVersion7(BaseTime), Quantity.CreatePositive(1).Value, kwdPrice)]);

        DiscountOutcome outcome = kwdPromo.Calculate(kwdCtx).Value;
        Assert.Equal(1250, outcome.TotalGoodsDiscount.MinorUnits);
        Assert.Equal(Currency.Kwd, outcome.TotalGoodsDiscount.Currency);

        Assert.True(PercentageDiscount.Create(Guid.Empty, 10m).IsFailure);
        Assert.True(PercentageDiscount.Create(storeId, 0m).IsFailure);
        Assert.True(PercentageDiscount.Create(storeId, 101m).IsFailure);
        Assert.True(FixedDiscount.Create(storeId, Money.Zero(Currency.Egp), FixedDiscountMode.PerUnit).IsFailure);
        Assert.True(BuyXGetYDiscount.Create(storeId, 0, 1, 50m).IsFailure);
        Assert.True(MultiBuyDiscount.Create(storeId, 1, Egp(100)).IsFailure);
        Assert.True(BundleDiscount.Create(storeId, [], Egp(100)).IsFailure);
    }

    private static SkuId NewSku() => SkuId.From(Guid.CreateVersion7(BaseTime));

    private static Money Egp(decimal amount) => Money.FromMajorUnits(amount, Currency.Egp).Value;

    private static PricingLine Line(SkuId sku, Guid storeId, decimal unitPrice, int qty) =>
        new(sku, storeId, Guid.CreateVersion7(BaseTime), Quantity.CreatePositive(qty).Value, Egp(unitPrice));

    private static PricingContext Context(params PricingLine[] lines) =>
        new(BaseTime, Currency.Egp, lines);

    private static PricingContext ContextWithShipping(
        IReadOnlyDictionary<Guid, Money> shipping,
        params PricingLine[] lines) =>
        new(BaseTime, Currency.Egp, lines, VendorShippingFees: shipping);

    private static Money AllocationFor(DiscountOutcome outcome, SkuId sku)
    {
        foreach (LineDiscountAllocation allocation in outcome.LineAllocations)
        {
            if (allocation.SkuId == sku)
            {
                return allocation.DiscountAmount;
            }
        }

        return Money.Zero(outcome.TotalGoodsDiscount.Currency);
    }
}
