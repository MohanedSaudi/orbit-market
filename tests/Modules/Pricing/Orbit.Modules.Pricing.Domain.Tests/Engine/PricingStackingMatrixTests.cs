using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Domain.Tests.Engine;

public sealed class PricingStackingMatrixTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, 0, 500)]
    [InlineData(2, 500, 500)]
    [InlineData(3, 500, 1000)]
    [InlineData(4, 1000, 1000)]
    [InlineData(5, 1000, 1500)]
    public void UsPrc02_BogoMatrix_RepeatsPerPairAndAllocatesCheapestLine(
        int quantity,
        decimal expectedDiscount,
        decimal expectedNet)
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        SkuId sku = NewSku();
        PriceList list = CreatePricedList(storeId, NewId(), 0, clock, (sku, "BOGO-1", 50000));

        PromotionCandidate bogo = PromotionCandidate.Create(
            NewId(),
            storeId,
            "BOGO",
            PromotionStage.Item,
            PromotionStackingGroup.Exclusive,
            priority: 10,
            startsAt: BaseTime.AddDays(-1),
            BuyXGetYDiscount.BuyOneGetOneFree(storeId).Value).Value;

        PriceSnapshot snapshot = PricingEngine.PriceCart(
            [new CartLineInput(sku, quantity)],
            [list],
            ZeroTaxPolicy(),
            clock,
            new PricingPromotionsRequest(Promotions: [bogo])).Value;

        Assert.Equal(Egp(expectedDiscount), snapshot.TotalDiscount);
        Assert.Equal(Egp(expectedNet), snapshot.TotalNet);
        AssertReconciledVendorFunded(snapshot);
    }

    [Theory]
    [InlineData(1, 0, 500)]
    [InlineData(2, 250, 750)]
    [InlineData(3, 250, 1250)]
    [InlineData(4, 500, 1500)]
    public void UsPrc03_SecondAtHalfPriceMatrix_TwoShirtsAt500Total750(
        int quantity,
        decimal expectedDiscount,
        decimal expectedNet)
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        SkuId sku = NewSku();
        PriceList list = CreatePricedList(storeId, NewId(), 0, clock, (sku, "SHIRT", 50000));

        PromotionCandidate secondHalf = PromotionCandidate.Create(
            NewId(),
            storeId,
            "Second at 50%",
            PromotionStage.Item,
            PromotionStackingGroup.Exclusive,
            priority: 10,
            startsAt: BaseTime.AddDays(-1),
            BuyXGetYDiscount.SecondAtHalfPrice(storeId).Value).Value;

        PriceSnapshot snapshot = PricingEngine.PriceCart(
            [new CartLineInput(sku, quantity)],
            [list],
            ZeroTaxPolicy(),
            clock,
            new PricingPromotionsRequest(Promotions: [secondHalf])).Value;

        Assert.Equal(Egp(expectedDiscount), snapshot.TotalDiscount);
        Assert.Equal(Egp(expectedNet), snapshot.TotalNet);
        AssertReconciledVendorFunded(snapshot);
    }

    [Theory]
    [InlineData(400, false, 0, 0)]
    [InlineData(500, true, 100, 400)]
    [InlineData(1000, true, 200, 800)]
    [InlineData(2000, true, 200, 1800)]
    public void UsPrc04_Coupon20PercentMax200MinBasket500_RefusesBelowMinAndCapsAt200(
        decimal basketPrice,
        bool expectSuccess,
        decimal expectedDiscount,
        decimal expectedNet)
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        SkuId sku = NewSku();
        PriceList list = CreatePricedList(storeId, NewId(), 0, clock, (sku, "ITEM", (long)(basketPrice * 100)));

        CouponCandidate save20 = CouponCandidate.CreatePercentage(
            NewId(),
            "SAVE20",
            storeId,
            percentage: 20m,
            maxDiscount: Egp(200),
            minimumBasket: Egp(500)).Value;

        Result<PriceSnapshot> result = PricingEngine.PriceCart(
            [new CartLineInput(sku, 1)],
            [list],
            ZeroTaxPolicy(),
            clock,
            new PricingPromotionsRequest(Coupons: [save20]));

        Assert.Equal(expectSuccess, result.IsSuccess);
        if (!expectSuccess)
        {
            Assert.Equal(PricingEngineErrors.CouponMinimumBasketNotMet.Code, result.Error.Code);
            return;
        }

        Assert.Equal(Egp(expectedDiscount), result.Value.TotalDiscount);
        Assert.Equal(Egp(expectedNet), result.Value.TotalNet);
        AssertReconciledVendorFunded(result.Value);
    }

    [Theory]
    [InlineData(1000, null, 70, false, 700, 300)]
    [InlineData(1000, 600, 70, false, 400, 600)]
    [InlineData(1000, 200, 70, false, 700, 300)]
    [InlineData(1000, 600, 70, true, 0, 1000)]
    public void GuardrailMatrix_TightestOfFloorMaxDiscountPercentAndBlockedCategoryWins(
        decimal unitPrice,
        int? floorMajor,
        decimal maxDiscountPct,
        bool isBlockedCategory,
        decimal expectedDiscount,
        decimal expectedNet)
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        Guid categoryId = NewId();
        SkuId sku = NewSku();
        PriceList list = CreatePricedList(storeId, categoryId, 0, clock, (sku, "GUARD", (long)(unitPrice * 100)));

        PromotionCandidate exclusive50 = PromotionCandidate.Create(
            NewId(), storeId, "Ex50", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            10, BaseTime.AddDays(-1), PercentageDiscount.Create(storeId, 50m).Value).Value;
        PromotionCandidate stackable30 = PromotionCandidate.Create(
            NewId(), storeId, "St30", PromotionStage.Item, PromotionStackingGroup.Stackable,
            5, BaseTime.AddDays(-1), PercentageDiscount.Create(storeId, 30m).Value).Value;
        CouponCandidate coupon25 = CouponCandidate.CreatePercentage(NewId(), "C25", storeId, 25m).Value;

        PricingGuardrails guardrails = PricingGuardrails.Create(
            maxDiscountPercentage: maxDiscountPct,
            blockedCategoryIds: isBlockedCategory ? new HashSet<Guid> { categoryId } : null).Value;

        if (isBlockedCategory)
        {
            Result<PriceSnapshot> couponRefused = PricingEngine.PriceCart(
                [new CartLineInput(sku, 1, PriceFloor: floorMajor.HasValue ? Egp(floorMajor.Value) : null)],
                [list],
                ZeroTaxPolicy(),
                clock,
                new PricingPromotionsRequest(
                    Promotions: [exclusive50, stackable30],
                    Coupons: [coupon25],
                    Guardrails: guardrails));
            Assert.True(couponRefused.IsFailure);
            Assert.Equal(PricingEngineErrors.CouponNoEligibleItems.Code, couponRefused.Error.Code);
        }

        PriceSnapshot snapshot = PricingEngine.PriceCart(
            [new CartLineInput(sku, 1, PriceFloor: floorMajor.HasValue ? Egp(floorMajor.Value) : null)],
            [list],
            ZeroTaxPolicy(),
            clock,
            new PricingPromotionsRequest(
                Promotions: [exclusive50, stackable30],
                Coupons: isBlockedCategory ? [] : [coupon25],
                Guardrails: guardrails)).Value;

        Assert.Equal(Egp(expectedDiscount), snapshot.TotalDiscount);
        Assert.Equal(Egp(expectedNet), snapshot.TotalNet);
        AssertReconciledVendorFunded(snapshot);
    }

    [Theory]
    [InlineData(false, false, false, 0, 0, 0)]
    [InlineData(false, true, true, 30, 0, 0)]
    [InlineData(true, false, true, 0, 50, 1)]
    [InlineData(true, true, true, 30, 50, 0)]
    public void UsPrc05_FlashSaleCouponMatrix_EnforcesExclusionUnlessExplicitlyAllowed(
        bool includeRegularLine,
        bool allowFlashSaleItems,
        bool expectSuccess,
        decimal expectedFlashDiscount,
        decimal expectedRegularDiscount,
        int expectedExcludedCount)
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        SkuId flashSku = NewSku();
        SkuId regularSku = NewSku();
        PriceList list = CreatePricedList(storeId, NewId(), 0, clock, (flashSku, "FLASH", 50000), (regularSku, "REG", 50000));

        CouponCandidate coupon = CouponCandidate.CreatePercentage(
            NewId(),
            "SAVE10",
            storeId,
            percentage: 10m,
            allowFlashSaleItems: allowFlashSaleItems).Value;

        List<CartLineInput> lines = [new(flashSku, 1, IsFlashSale: true, FlashSaleUnitPrice: Egp(300))];
        if (includeRegularLine)
        {
            lines.Add(new CartLineInput(regularSku, 1));
        }

        Result<PriceSnapshot> result = PricingEngine.PriceCart(
            lines,
            [list],
            ZeroTaxPolicy(),
            clock,
            new PricingPromotionsRequest(Coupons: [coupon]));

        Assert.Equal(expectSuccess, result.IsSuccess);
        if (!expectSuccess)
        {
            Assert.Equal(PricingEngineErrors.CouponNotAllowedOnFlashSale.Code, result.Error.Code);
            return;
        }

        PriceSnapshot snapshot = result.Value;
        PriceSnapshotLine flashLine = Assert.Single(snapshot.Lines, l => l.SkuId == flashSku);
        Assert.Equal(Egp(300), flashLine.UnitPrice);
        Assert.Equal(Egp(expectedFlashDiscount), flashLine.DiscountAmount);
        Assert.Equal(expectedExcludedCount, snapshot.ExcludedCouponLines!.Count);

        if (includeRegularLine)
        {
            PriceSnapshotLine regularLine = Assert.Single(snapshot.Lines, l => l.SkuId == regularSku);
            Assert.Equal(Egp(expectedRegularDiscount), regularLine.DiscountAmount);
        }

        AssertReconciledVendorFunded(snapshot);
    }

    [Fact]
    public void FullPipelineMatrix_ItemThenBasketBundleThenCouponThenShipping_AppliesVendorScopedWithProRataRemainder()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeA = NewId();
        Guid storeB = NewId();
        SkuId shirt = NewSku();
        SkuId belt = NewSku();
        SkuId otherVendorSku = NewSku();

        PriceList listA = CreatePricedList(storeA, NewId(), 5000, clock, (shirt, "SHIRT", 60000), (belt, "BELT", 40000));
        PriceList listB = CreatePricedList(storeB, NewId(), 6000, clock, (otherVendorSku, "OTHER", 50000));

        // Exclusive item: 10% (100 off) vs 5% (50 off) -> 10% wins; stackable 50 EGP per order adds on top -> 1000 - 150 = 850.
        PromotionCandidate ex5 = PromotionCandidate.Create(
            NewId(), storeA, "Ex 5%", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            100, BaseTime.AddDays(-5), PercentageDiscount.Create(storeA, 5m).Value).Value;
        PromotionCandidate ex10 = PromotionCandidate.Create(
            NewId(), storeA, "Ex 10%", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            1, BaseTime.AddDays(-1), PercentageDiscount.Create(storeA, 10m).Value).Value;
        PromotionCandidate stack50 = PromotionCandidate.Create(
            NewId(), storeA, "Stack 50", PromotionStage.Item, PromotionStackingGroup.Stackable,
            1, BaseTime.AddDays(-1), FixedDiscount.Create(storeA, Egp(50), FixedDiscountMode.PerOrder).Value).Value;

        // Basket threshold: Spend 800 get 100 off (850 >= 800 -> applies, drops storeA to 750).
        PromotionCandidate basket100 = PromotionCandidate.Create(
            NewId(), storeA, "Spend 800 Get 100", PromotionStage.Basket, PromotionStackingGroup.Exclusive,
            1, BaseTime.AddDays(-1), ThresholdDiscount.Create(storeA, Egp(800), Egp(100)).Value).Value;

        // Coupon: 10% stackable on 750 -> 75 off -> net 675.
        CouponCandidate coupon10 = CouponCandidate.CreatePercentage(NewId(), "TEN", storeA, 10m, isStackable: true).Value;

        // Free shipping above 600 -> 675 >= 600 -> Store A shipping 50 -> 0; Store B untouched (60).
        PromotionCandidate freeShip = PromotionCandidate.Create(
            NewId(), storeA, "FreeShip >= 600", PromotionStage.Shipping, PromotionStackingGroup.Exclusive,
            1, BaseTime.AddDays(-1), FreeShippingDiscount.Create(storeA, Egp(600)).Value).Value;

        PriceSnapshot snapshot = PricingEngine.PriceCart(
            [new CartLineInput(shirt, 1), new CartLineInput(belt, 1), new CartLineInput(otherVendorSku, 1)],
            [listA, listB],
            ZeroTaxPolicy(),
            clock,
            new PricingPromotionsRequest(
                Promotions: [ex5, ex10, stack50, basket100, freeShip],
                Coupons: [coupon10])).Value;

        // Store A: 1000 -> 675 net (325 discount), 0 shipping; Store B: 500 net (0 discount), 60 shipping.
        Assert.Equal(Egp(325), snapshot.TotalDiscount);
        Assert.Equal(Egp(1175), snapshot.TotalNet);
        Assert.Equal(Egp(50), snapshot.TotalShippingDiscount);
        Assert.Equal(Egp(60), snapshot.TotalShipping);
        Assert.Equal(Egp(1235), snapshot.GrandTotal);
        Assert.Equal(Egp(500), Assert.Single(snapshot.Lines, l => l.SkuId == otherVendorSku).NetAmount);
        Assert.DoesNotContain(snapshot.AppliedDiscounts!, d => d.SourceId == ex5.PromotionId);
        AssertReconciledVendorFunded(snapshot);
    }

    private static Guid NewId() => Guid.CreateVersion7(BaseTime);

    private static SkuId NewSku() => SkuId.From(Guid.CreateVersion7(BaseTime));

    private static Money Egp(decimal amount) => Money.FromMajorUnits(amount, Currency.Egp).Value;

    private static PricingPolicy ZeroTaxPolicy() => PricingPolicy.Create(0m, 0.10m).Value;

    private static PriceList CreatePricedList(
        Guid storeId,
        Guid categoryId,
        long flatShippingMinorUnits,
        TimeProvider clock,
        params (SkuId SkuId, string SkuCode, long PriceMinorUnits)[] items)
    {
        PriceList list = PriceList.CreateDefault(
            storeId,
            Money.FromMinorUnits(flatShippingMinorUnits, Currency.Egp).Value,
            clock).Value;

        foreach ((SkuId skuId, string skuCode, long priceMinorUnits) in items)
        {
            list.EnsureDefaultEntry(skuId, categoryId, skuCode, 0m, clock);
            list.SetPrice(skuId, Money.FromMinorUnits(priceMinorUnits, Currency.Egp).Value, null, clock);
        }

        list.ClearDomainEvents();
        return list;
    }

    private static void AssertReconciledVendorFunded(PriceSnapshot snapshot)
    {
        Assert.NotNull(snapshot.AppliedDiscounts);
        Assert.All(snapshot.AppliedDiscounts, d => Assert.Equal(DiscountFunding.Vendor, d.Funding));

        foreach (PriceSnapshotLine line in snapshot.Lines)
        {
            long allocated = snapshot.AppliedDiscounts
                .SelectMany(d => d.LineAllocations)
                .Where(a => a.SkuId == line.SkuId)
                .Sum(a => a.DiscountAmount.MinorUnits);
            Assert.Equal(line.DiscountAmount.MinorUnits, allocated);
        }
    }
}
