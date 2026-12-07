using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Tests.Engine;

public sealed class PricingStackingEngineTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PriceCart_SpecWorkedExample_TwoShirtsSecondAtHalfPlusSave10_Allocates450And225WithVendorFunding()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        Guid categoryId = NewId();
        SkuId shirt1 = NewSku();
        SkuId shirt2 = NewSku();

        PriceList list = CreatePricedList(
            storeId,
            categoryId,
            flatShippingMinorUnits: 5000,
            clock,
            (shirt1, "SHIRT-1", 50000, 0.14m),
            (shirt2, "SHIRT-2", 50000, 0.14m));

        PromotionCandidate secondAtHalf = PromotionCandidate.Create(
            NewId(),
            storeId,
            "Second at 50%",
            PromotionStage.Item,
            PromotionStackingGroup.Exclusive,
            priority: 10,
            startsAt: BaseTime.AddDays(-1),
            BuyXGetYDiscount.SecondAtHalfPrice(storeId).Value).Value;

        CouponCandidate save10 = CouponCandidate.CreatePercentage(
            NewId(),
            "SAVE10",
            storeId,
            percentage: 10m,
            isStackable: true).Value;

        PricingPolicy policy = PricingPolicy.Create(defaultTaxRate: 0.14m, defaultCommissionRate: 0.10m).Value;
        PricingPromotionsRequest request = new(
            Promotions: [secondAtHalf],
            Coupons: [save10],
            Guardrails: PricingGuardrails.Default);

        Result<PriceSnapshot> result = PricingEngine.PriceCart(
            [new CartLineInput(shirt1, 1), new CartLineInput(shirt2, 1)],
            [list],
            policy,
            clock,
            request);

        Assert.True(result.IsSuccess);
        PriceSnapshot snapshot = result.Value;

        Assert.Equal(Egp(1000), snapshot.TotalGross);
        Assert.Equal(Egp(325), snapshot.TotalDiscount);
        Assert.Equal(Egp(675), snapshot.TotalNet);
        Assert.Equal(Egp(50), snapshot.TotalShipping);
        Assert.Equal(Egp(725), snapshot.GrandTotal);

        PriceSnapshotLine line1 = Assert.Single(snapshot.Lines, l => l.SkuId == shirt1);
        PriceSnapshotLine line2 = Assert.Single(snapshot.Lines, l => l.SkuId == shirt2);

        Assert.Equal(Egp(50), line1.DiscountAmount);
        Assert.Equal(Egp(450), line1.NetAmount);
        Assert.Equal(Egp(275), line2.DiscountAmount);
        Assert.Equal(Egp(225), line2.NetAmount);

        // VAT-inclusive 14% recalculated on net amounts (45000*0.14/1.14 = 5526; 22500*0.14/1.14 = 2763)
        Assert.Equal(5526, line1.TaxAmount.MinorUnits);
        Assert.Equal(2763, line2.TaxAmount.MinorUnits);
        Assert.Equal(8289, snapshot.TotalTax.MinorUnits);

        Assert.NotNull(snapshot.AppliedDiscounts);
        Assert.Equal(2, snapshot.AppliedDiscounts.Count);
        Assert.All(snapshot.AppliedDiscounts, d => Assert.Equal(DiscountFunding.Vendor, d.Funding));
    }

    [Fact]
    public void PriceCart_CouponProRataAllocation_AssignsRoundingRemainderToLastLine()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        Guid categoryId = NewId();
        SkuId sku1 = NewSku();
        SkuId sku2 = NewSku();
        SkuId sku3 = NewSku();

        PriceList list = CreatePricedList(
            storeId,
            categoryId,
            flatShippingMinorUnits: 0,
            clock,
            (sku1, "A", 10000, 0m),
            (sku2, "B", 10000, 0m),
            (sku3, "C", 10000, 0m));

        CouponCandidate coupon = CouponCandidate.CreateFixedAmount(
            NewId(),
            "ONE-EGP",
            storeId,
            Money.FromMinorUnits(100, Currency.Egp).Value).Value;

        PricingPolicy policy = PricingPolicy.Create(0m, 0.10m).Value;
        Result<PriceSnapshot> result = PricingEngine.PriceCart(
            [new CartLineInput(sku1, 1), new CartLineInput(sku2, 1), new CartLineInput(sku3, 1)],
            [list],
            policy,
            clock,
            new PricingPromotionsRequest(Coupons: [coupon], Guardrails: PricingGuardrails.Default));

        Assert.True(result.IsSuccess);
        PriceSnapshot snapshot = result.Value;

        Assert.Equal(100, snapshot.TotalDiscount.MinorUnits);
        Assert.Equal(33, snapshot.Lines[0].DiscountAmount.MinorUnits);
        Assert.Equal(33, snapshot.Lines[1].DiscountAmount.MinorUnits);
        Assert.Equal(34, snapshot.Lines[2].DiscountAmount.MinorUnits);
        Assert.Equal(9967, snapshot.Lines[0].NetAmount.MinorUnits);
        Assert.Equal(9967, snapshot.Lines[1].NetAmount.MinorUnits);
        Assert.Equal(9966, snapshot.Lines[2].NetAmount.MinorUnits);
    }

    [Fact]
    public void PriceCart_ExclusiveAndStackableItemPromotions_BestExclusiveWinsPerLineAndStackableAddsOnTop()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        Guid categoryId = NewId();
        SkuId sku = NewSku();

        PriceList list = CreatePricedList(storeId, categoryId, 0, clock, (sku, "ITEM-1", 100000, 0m));

        PromotionCandidate exclusive10 = PromotionCandidate.Create(
            NewId(),
            storeId,
            "Exclusive 10%",
            PromotionStage.Item,
            PromotionStackingGroup.Exclusive,
            priority: 100,
            startsAt: BaseTime.AddDays(-5),
            PercentageDiscount.Create(storeId, 10m).Value).Value;

        PromotionCandidate exclusive20 = PromotionCandidate.Create(
            NewId(),
            storeId,
            "Exclusive 20%",
            PromotionStage.Item,
            PromotionStackingGroup.Exclusive,
            priority: 1,
            startsAt: BaseTime.AddDays(-1),
            PercentageDiscount.Create(storeId, 20m).Value).Value;

        PromotionCandidate stackable50 = PromotionCandidate.Create(
            NewId(),
            storeId,
            "Stackable 50 EGP",
            PromotionStage.Item,
            PromotionStackingGroup.Stackable,
            priority: 5,
            startsAt: BaseTime.AddDays(-2),
            FixedDiscount.Create(storeId, Egp(50), FixedDiscountMode.PerUnit).Value).Value;

        PricingPolicy policy = PricingPolicy.Create(0m, 0.10m).Value;
        Result<PriceSnapshot> result = PricingEngine.PriceCart(
            [new CartLineInput(sku, 1)],
            [list],
            policy,
            clock,
            new PricingPromotionsRequest(Promotions: [exclusive10, exclusive20, stackable50]));

        Assert.True(result.IsSuccess);
        PriceSnapshot snapshot = result.Value;

        // 20% (200 EGP) beats 10% (100 EGP), then +50 EGP stackable = 250 EGP discount, 750 EGP net
        Assert.Equal(Egp(250), snapshot.TotalDiscount);
        Assert.Equal(Egp(750), snapshot.TotalNet);
        Assert.NotNull(snapshot.AppliedDiscounts);
        Assert.Equal(2, snapshot.AppliedDiscounts.Count);
        Assert.Contains(snapshot.AppliedDiscounts, d => d.SourceId == exclusive20.PromotionId);
        Assert.Contains(snapshot.AppliedDiscounts, d => d.SourceId == stackable50.PromotionId);
        Assert.DoesNotContain(snapshot.AppliedDiscounts, d => d.SourceId == exclusive10.PromotionId);
    }

    [Fact]
    public void PriceCart_ExclusiveTieBreaking_HigherPriorityThenEarlierStartDateThenIdWins()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        Guid categoryId = NewId();
        SkuId sku = NewSku();
        PriceList list = CreatePricedList(storeId, categoryId, 0, clock, (sku, "TIE-1", 50000, 0m));
        PricingPolicy policy = PricingPolicy.Create(0m, 0.10m).Value;

        // Case 1: Equal benefit (100 EGP) -> higher priority wins
        PromotionCandidate lowPriority = PromotionCandidate.Create(
            NewId(), storeId, "LowPri", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            priority: 1, startsAt: BaseTime.AddDays(-10), PercentageDiscount.Create(storeId, 20m).Value).Value;
        PromotionCandidate highPriority = PromotionCandidate.Create(
            NewId(), storeId, "HighPri", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            priority: 5, startsAt: BaseTime.AddDays(-1), FixedDiscount.Create(storeId, Egp(100), FixedDiscountMode.PerUnit).Value).Value;

        PriceSnapshot priResult = PricingEngine.PriceCart(
            [new CartLineInput(sku, 1)], [list], policy, clock,
            new PricingPromotionsRequest(Promotions: [lowPriority, highPriority])).Value;
        Assert.Equal(highPriority.PromotionId, Assert.Single(priResult.AppliedDiscounts!).SourceId);

        // Case 2: Equal benefit + equal priority -> earlier StartsAt wins
        PromotionCandidate earlierStart = PromotionCandidate.Create(
            NewId(), storeId, "Earlier", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            priority: 5, startsAt: BaseTime.AddDays(-10), FixedDiscount.Create(storeId, Egp(100), FixedDiscountMode.PerUnit).Value).Value;
        PromotionCandidate laterStart = PromotionCandidate.Create(
            NewId(), storeId, "Later", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            priority: 5, startsAt: BaseTime.AddDays(-2), PercentageDiscount.Create(storeId, 20m).Value).Value;

        PriceSnapshot dateResult = PricingEngine.PriceCart(
            [new CartLineInput(sku, 1)], [list], policy, clock,
            new PricingPromotionsRequest(Promotions: [laterStart, earlierStart])).Value;
        Assert.Equal(earlierStart.PromotionId, Assert.Single(dateResult.AppliedDiscounts!).SourceId);

        // Case 3: Equal benefit + equal priority + equal StartsAt -> smaller PromotionId wins deterministically
        Guid smallerId = new("00000000-0000-0000-0000-000000000001");
        Guid largerId = new("00000000-0000-0000-0000-000000000002");
        PromotionCandidate firstId = PromotionCandidate.Create(
            smallerId, storeId, "Id1", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            priority: 5, startsAt: BaseTime.AddDays(-2), PercentageDiscount.Create(storeId, 20m).Value).Value;
        PromotionCandidate secondId = PromotionCandidate.Create(
            largerId, storeId, "Id2", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            priority: 5, startsAt: BaseTime.AddDays(-2), FixedDiscount.Create(storeId, Egp(100), FixedDiscountMode.PerUnit).Value).Value;

        PriceSnapshot idResult = PricingEngine.PriceCart(
            [new CartLineInput(sku, 1)], [list], policy, clock,
            new PricingPromotionsRequest(Promotions: [secondId, firstId])).Value;
        Assert.Equal(smallerId, Assert.Single(idResult.AppliedDiscounts!).SourceId);
    }

    [Fact]
    public void PriceCart_BasketPromotions_OperateOnPostItemDiscountedSubtotalWithExclusiveAndStackable()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        Guid categoryId = NewId();
        SkuId sku1 = NewSku();
        SkuId sku2 = NewSku();

        PriceList list = CreatePricedList(
            storeId, categoryId, 0, clock,
            (sku1, "A", 60000, 0m),
            (sku2, "B", 60000, 0m));

        // 25% item discount drops subtotal from 1200 to 900
        PromotionCandidate item25 = PromotionCandidate.Create(
            NewId(), storeId, "Item 25%", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            priority: 1, startsAt: BaseTime.AddDays(-1), PercentageDiscount.Create(storeId, 25m).Value).Value;

        // Threshold 1000 should NOT trigger on 900 discounted subtotal
        PromotionCandidate threshold1000 = PromotionCandidate.Create(
            NewId(), storeId, "Spend 1000 Get 200", PromotionStage.Basket, PromotionStackingGroup.Exclusive,
            priority: 10, startsAt: BaseTime.AddDays(-1), ThresholdDiscount.Create(storeId, Egp(1000), Egp(200)).Value).Value;

        // Threshold 800 DOES trigger on 900 discounted subtotal (100 off)
        PromotionCandidate threshold800 = PromotionCandidate.Create(
            NewId(), storeId, "Spend 800 Get 100", PromotionStage.Basket, PromotionStackingGroup.Exclusive,
            priority: 5, startsAt: BaseTime.AddDays(-1), ThresholdDiscount.Create(storeId, Egp(800), Egp(100)).Value).Value;

        // Stackable basket promo: 50 off on order
        PromotionCandidate stackableBasket = PromotionCandidate.Create(
            NewId(), storeId, "Extra 50", PromotionStage.Basket, PromotionStackingGroup.Stackable,
            priority: 1, startsAt: BaseTime.AddDays(-1), FixedDiscount.Create(storeId, Egp(50), FixedDiscountMode.PerOrder).Value).Value;

        PricingPolicy policy = PricingPolicy.Create(0m, 0.10m).Value;
        Result<PriceSnapshot> result = PricingEngine.PriceCart(
            [new CartLineInput(sku1, 1), new CartLineInput(sku2, 1)],
            [list],
            policy,
            clock,
            new PricingPromotionsRequest(Promotions: [item25, threshold1000, threshold800, stackableBasket]));

        Assert.True(result.IsSuccess);
        PriceSnapshot snapshot = result.Value;

        // 1200 - 300 (item) - 100 (basket exclusive) - 50 (basket stackable) = 750
        Assert.Equal(Egp(450), snapshot.TotalDiscount);
        Assert.Equal(Egp(750), snapshot.TotalNet);
        Assert.DoesNotContain(snapshot.AppliedDiscounts!, d => d.SourceId == threshold1000.PromotionId);
        Assert.Contains(snapshot.AppliedDiscounts!, d => d.SourceId == threshold800.PromotionId);
        Assert.Contains(snapshot.AppliedDiscounts!, d => d.SourceId == stackableBasket.PromotionId);
    }

    [Fact]
    public void PriceCart_UsPrc04Coupon_RefusesBelowMinimumBasketAndCapsAtMaxDiscount()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        Guid categoryId = NewId();
        SkuId skuSmall = NewSku();
        SkuId skuLarge = NewSku();

        PriceList list = CreatePricedList(
            storeId, categoryId, 0, clock,
            (skuSmall, "SMALL", 40000, 0m),
            (skuLarge, "LARGE", 200000, 0m));

        CouponCandidate save20 = CouponCandidate.CreatePercentage(
            NewId(),
            "SAVE20",
            storeId,
            percentage: 20m,
            maxDiscount: Egp(200),
            minimumBasket: Egp(500)).Value;

        PricingPolicy policy = PricingPolicy.Create(0m, 0.10m).Value;

        // Basket of 400 < 500 minimum -> refused with reason
        Result<PriceSnapshot> refused = PricingEngine.PriceCart(
            [new CartLineInput(skuSmall, 1)],
            [list],
            policy,
            clock,
            new PricingPromotionsRequest(Coupons: [save20]));

        Assert.True(refused.IsFailure);
        Assert.Equal(PricingEngineErrors.CouponMinimumBasketNotMet.Code, refused.Error.Code);

        // Basket of 2000 -> 20% = 400 capped to 200
        Result<PriceSnapshot> capped = PricingEngine.PriceCart(
            [new CartLineInput(skuLarge, 1)],
            [list],
            policy,
            clock,
            new PricingPromotionsRequest(Coupons: [save20]));

        Assert.True(capped.IsSuccess);
        Assert.Equal(Egp(200), capped.Value.TotalDiscount);
        Assert.Equal(Egp(1800), capped.Value.TotalNet);
    }

    [Fact]
    public void PriceCart_CouponConstraints_RejectsMultipleCouponsAndForbiddenStacking()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        Guid categoryId = NewId();
        SkuId sku = NewSku();
        PriceList list = CreatePricedList(storeId, categoryId, 0, clock, (sku, "SKU-1", 100000, 0m));
        PricingPolicy policy = PricingPolicy.Create(0m, 0.10m).Value;

        CouponCandidate c1 = CouponCandidate.CreatePercentage(NewId(), "C1", storeId, 10m).Value;
        CouponCandidate c2 = CouponCandidate.CreatePercentage(NewId(), "C2", storeId, 5m).Value;

        // Two coupons rejected (one coupon per order)
        Result<PriceSnapshot> multi = PricingEngine.PriceCart(
            [new CartLineInput(sku, 1)], [list], policy, clock,
            new PricingPromotionsRequest(Coupons: [c1, c2]));
        Assert.True(multi.IsFailure);
        Assert.Equal(PricingEngineErrors.MultipleCouponsNotAllowed.Code, multi.Error.Code);

        // Promotion forbids coupon stacking
        PromotionCandidate noCouponPromo = PromotionCandidate.Create(
            NewId(), storeId, "NoCoupon", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            priority: 1, startsAt: BaseTime.AddDays(-1), PercentageDiscount.Create(storeId, 15m).Value,
            allowsCouponStacking: false).Value;

        Result<PriceSnapshot> blockedByPromo = PricingEngine.PriceCart(
            [new CartLineInput(sku, 1)], [list], policy, clock,
            new PricingPromotionsRequest(Promotions: [noCouponPromo], Coupons: [c1]));
        Assert.True(blockedByPromo.IsFailure);
        Assert.Equal(PricingEngineErrors.CouponStackingNotAllowed.Code, blockedByPromo.Error.Code);

        // Non-stackable coupon when promotion applied
        PromotionCandidate normalPromo = PromotionCandidate.Create(
            NewId(), storeId, "Promo10", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            priority: 1, startsAt: BaseTime.AddDays(-1), PercentageDiscount.Create(storeId, 10m).Value,
            allowsCouponStacking: true).Value;
        CouponCandidate nonStackableCoupon = CouponCandidate.CreatePercentage(
            NewId(), "NOSTACK", storeId, 10m, isStackable: false).Value;

        Result<PriceSnapshot> blockedByCoupon = PricingEngine.PriceCart(
            [new CartLineInput(sku, 1)], [list], policy, clock,
            new PricingPromotionsRequest(Promotions: [normalPromo], Coupons: [nonStackableCoupon]));
        Assert.True(blockedByCoupon.IsFailure);
        Assert.Equal(PricingEngineErrors.CouponStackingNotAllowed.Code, blockedByCoupon.Error.Code);
    }

    [Fact]
    public void PriceCart_FlashSaleExclusion_RejectsFlashOnlyAndExcludesFlashLineInMixedCart()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        Guid categoryId = NewId();
        SkuId flashSku = NewSku();
        SkuId regularSku = NewSku();

        PriceList list = CreatePricedList(
            storeId, categoryId, 0, clock,
            (flashSku, "FLASH", 50000, 0m),
            (regularSku, "REG", 50000, 0m));

        CouponCandidate save10 = CouponCandidate.CreatePercentage(NewId(), "SAVE10", storeId, 10m).Value;
        PricingPolicy policy = PricingPolicy.Create(0m, 0.10m).Value;

        // Flash-only cart rejects coupon
        Result<PriceSnapshot> flashOnly = PricingEngine.PriceCart(
            [new CartLineInput(flashSku, 1, IsFlashSale: true, FlashSaleUnitPrice: Egp(350))],
            [list],
            policy,
            clock,
            new PricingPromotionsRequest(Coupons: [save10]));

        Assert.True(flashOnly.IsFailure);
        Assert.Equal(PricingEngineErrors.CouponNotAllowedOnFlashSale.Code, flashOnly.Error.Code);

        // Mixed cart: flash item uses FlashSaleUnitPrice (350) with 0 coupon discount and is recorded as excluded;
        // regular item gets 10% off (50 EGP -> 450 net)
        Result<PriceSnapshot> mixed = PricingEngine.PriceCart(
            [
                new CartLineInput(flashSku, 1, IsFlashSale: true, FlashSaleUnitPrice: Egp(350)),
                new CartLineInput(regularSku, 1),
            ],
            [list],
            policy,
            clock,
            new PricingPromotionsRequest(Coupons: [save10]));

        Assert.True(mixed.IsSuccess);
        PriceSnapshot snapshot = mixed.Value;

        PriceSnapshotLine flashLine = Assert.Single(snapshot.Lines, l => l.SkuId == flashSku);
        PriceSnapshotLine regularLine = Assert.Single(snapshot.Lines, l => l.SkuId == regularSku);

        Assert.Equal(Egp(350), flashLine.UnitPrice);
        Assert.Equal(Money.Zero(Currency.Egp), flashLine.DiscountAmount);
        Assert.Equal(Egp(350), flashLine.NetAmount);
        Assert.Equal(Egp(50), regularLine.DiscountAmount);
        Assert.Equal(Egp(450), regularLine.NetAmount);

        CouponLineExclusion exclusion = Assert.Single(snapshot.ExcludedCouponLines!);
        Assert.Equal(flashSku, exclusion.SkuId);
        Assert.Equal(PricingEngineErrors.CouponNotAllowedOnFlashSale.Code, exclusion.Reason.Code);
    }

    [Fact]
    public void PriceCart_Guardrails_NeverBreachesPriceFloorMaxDiscountPercentOrBlockedCategory()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        Guid normalCategory = NewId();
        Guid blockedCategory = NewId();
        SkuId floorSku = NewSku();
        SkuId capSku = NewSku();
        SkuId blockedSku = NewSku();

        PriceList list = PriceList.CreateDefault(storeId, Money.Zero(Currency.Egp), clock).Value;
        list.EnsureDefaultEntry(floorSku, normalCategory, "FLOOR", 0m, clock);
        list.SetPrice(floorSku, Egp(500), null, clock);
        list.EnsureDefaultEntry(capSku, normalCategory, "CAP", 0m, clock);
        list.SetPrice(capSku, Money.FromMinorUnits(1001, Currency.Egp).Value, null, clock);
        list.EnsureDefaultEntry(blockedSku, blockedCategory, "BLOCKED", 0m, clock);
        list.SetPrice(blockedSku, Egp(400), null, clock);

        PromotionCandidate exclusive50 = PromotionCandidate.Create(
            NewId(), storeId, "50% Off", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            priority: 10, startsAt: BaseTime.AddDays(-1), PercentageDiscount.Create(storeId, 50m).Value).Value;

        PromotionCandidate stackable30 = PromotionCandidate.Create(
            NewId(), storeId, "Extra 30%", PromotionStage.Item, PromotionStackingGroup.Stackable,
            priority: 5, startsAt: BaseTime.AddDays(-1), PercentageDiscount.Create(storeId, 30m).Value).Value;

        CouponCandidate coupon20 = CouponCandidate.CreatePercentage(NewId(), "EXTRA20", storeId, 20m).Value;

        PricingGuardrails guardrails = PricingGuardrails.Create(
            maxDiscountPercentage: 70m,
            blockedCategoryIds: new HashSet<Guid> { blockedCategory }).Value;

        PricingPolicy policy = PricingPolicy.Create(0m, 0.10m).Value;
        Result<PriceSnapshot> result = PricingEngine.PriceCart(
            [
                new CartLineInput(floorSku, 1, PriceFloor: Egp(400)),
                new CartLineInput(capSku, 1),
                new CartLineInput(blockedSku, 1),
            ],
            [list],
            policy,
            clock,
            new PricingPromotionsRequest(
                Promotions: [exclusive50, stackable30],
                Coupons: [coupon20],
                Guardrails: guardrails));

        Assert.True(result.IsSuccess);
        PriceSnapshot snapshot = result.Value;

        // floorSku: 500 with floor 400 -> max discount 100, net 400
        PriceSnapshotLine floorLine = Assert.Single(snapshot.Lines, l => l.SkuId == floorSku);
        Assert.Equal(Egp(100), floorLine.DiscountAmount);
        Assert.Equal(Egp(400), floorLine.NetAmount);

        // capSku: 1001 minor units @ 70% floor-truncated -> max discount 700 (69.93% <= 70%), net 301
        PriceSnapshotLine capLine = Assert.Single(snapshot.Lines, l => l.SkuId == capSku);
        Assert.Equal(700, capLine.DiscountAmount.MinorUnits);
        Assert.Equal(301, capLine.NetAmount.MinorUnits);

        // blockedSku: blocked category -> 0 discount, net 400
        PriceSnapshotLine blockedLine = Assert.Single(snapshot.Lines, l => l.SkuId == blockedSku);
        Assert.Equal(Money.Zero(Currency.Egp), blockedLine.DiscountAmount);
        Assert.Equal(Egp(400), blockedLine.NetAmount);

        // Sum of applied discount line allocations reconciles identically to each line's DiscountAmount
        foreach (PriceSnapshotLine line in snapshot.Lines)
        {
            long allocatedSum = snapshot.AppliedDiscounts!
                .SelectMany(d => d.LineAllocations)
                .Where(a => a.SkuId == line.SkuId)
                .Sum(a => a.DiscountAmount.MinorUnits);
            Assert.Equal(line.DiscountAmount.MinorUnits, allocatedSum);
        }

        Assert.All(snapshot.AppliedDiscounts!, d => Assert.Equal(DiscountFunding.Vendor, d.Funding));
    }

    [Fact]
    public void PriceCart_ShippingDiscountAndVendorIsolation_ScopingStaysWithinOwningVendor()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeA = NewId();
        Guid storeB = NewId();
        Guid categoryId = NewId();
        SkuId skuA = NewSku();
        SkuId skuB = NewSku();

        PriceList listA = CreatePricedList(storeA, categoryId, 5000, clock, (skuA, "A-1", 60000, 0m));
        PriceList listB = CreatePricedList(storeB, categoryId, 7500, clock, (skuB, "B-1", 60000, 0m));

        PromotionCandidate promoA = PromotionCandidate.Create(
            NewId(), storeA, "Store A 10%", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            priority: 1, startsAt: BaseTime.AddDays(-1), PercentageDiscount.Create(storeA, 10m).Value).Value;

        PromotionCandidate freeShipA = PromotionCandidate.Create(
            NewId(), storeA, "Store A FreeShip >= 500", PromotionStage.Shipping, PromotionStackingGroup.Exclusive,
            priority: 1, startsAt: BaseTime.AddDays(-1), FreeShippingDiscount.Create(storeA, Egp(500)).Value).Value;

        CouponCandidate couponA = CouponCandidate.CreatePercentage(NewId(), "A10", storeA, 10m).Value;

        PricingPolicy policy = PricingPolicy.Create(0m, 0.10m).Value;
        Result<PriceSnapshot> result = PricingEngine.PriceCart(
            [new CartLineInput(skuA, 1), new CartLineInput(skuB, 1)],
            [listA, listB],
            policy,
            clock,
            new PricingPromotionsRequest(Promotions: [promoA, freeShipA], Coupons: [couponA]));

        Assert.True(result.IsSuccess);
        PriceSnapshot snapshot = result.Value;

        // Store A: 600 - 60 (10%) = 540; coupon 10% of 540 = 54 -> net 486;
        // Free shipping threshold 500 evaluated on post-goods discounted subtotal (486 < 500 -> does NOT apply)
        PriceSnapshotLine lineA = Assert.Single(snapshot.Lines, l => l.SkuId == skuA);
        PriceSnapshotLine lineB = Assert.Single(snapshot.Lines, l => l.SkuId == skuB);
        Assert.Equal(Egp(486), lineA.NetAmount);
        Assert.Equal(Egp(600), lineB.NetAmount);
        Assert.Equal(Money.Zero(Currency.Egp), lineB.DiscountAmount);
        Assert.Equal(Egp(125), snapshot.TotalShipping);

        // Now with FreeShip threshold 450 (486 >= 450 -> applies ONLY to Store A shipping)
        PromotionCandidate freeShipA450 = PromotionCandidate.Create(
            NewId(), storeA, "Store A FreeShip >= 450", PromotionStage.Shipping, PromotionStackingGroup.Exclusive,
            priority: 1, startsAt: BaseTime.AddDays(-1), FreeShippingDiscount.Create(storeA, Egp(450)).Value).Value;

        PriceSnapshot withFreeShip = PricingEngine.PriceCart(
            [new CartLineInput(skuA, 1), new CartLineInput(skuB, 1)],
            [listA, listB],
            policy,
            clock,
            new PricingPromotionsRequest(Promotions: [promoA, freeShipA450], Coupons: [couponA])).Value;

        VendorShippingLine shipA = Assert.Single(withFreeShip.VendorShippings, s => s.StoreId == storeA);
        VendorShippingLine shipB = Assert.Single(withFreeShip.VendorShippings, s => s.StoreId == storeB);
        Assert.Equal(Money.Zero(Currency.Egp), shipA.ShippingAmount);
        Assert.Equal(Egp(50), shipA.ShippingDiscountAmount);
        Assert.Equal(Egp(75), shipB.ShippingAmount);
        Assert.Equal(Egp(50), withFreeShip.TotalShippingDiscount);
        Assert.Equal(Egp(75), withFreeShip.TotalShipping);
        Assert.All(withFreeShip.AppliedDiscounts!, d => Assert.Equal(DiscountFunding.Vendor, d.Funding));
    }

    [Fact]
    public void CandidateFactoriesAndGuardrails_RejectInvalidInputs()
    {
        Guid storeA = NewId();
        Guid storeB = NewId();
        IDiscountStrategy stratA = PercentageDiscount.Create(storeA, 10m).Value;

        Assert.True(PromotionCandidate.Create(Guid.Empty, storeA, "P", PromotionStage.Item, PromotionStackingGroup.Exclusive, 1, BaseTime, stratA).IsFailure);
        Assert.True(PromotionCandidate.Create(NewId(), Guid.Empty, "P", PromotionStage.Item, PromotionStackingGroup.Exclusive, 1, BaseTime, stratA).IsFailure);
        Assert.True(PromotionCandidate.Create(NewId(), storeA, " ", PromotionStage.Item, PromotionStackingGroup.Exclusive, 1, BaseTime, stratA).IsFailure);
        Assert.Equal(
            PricingEngineErrors.StoreMismatch.Code,
            PromotionCandidate.Create(NewId(), storeB, "P", PromotionStage.Item, PromotionStackingGroup.Exclusive, 1, BaseTime, stratA).Error.Code);

        Assert.True(CouponCandidate.CreatePercentage(Guid.Empty, "C", storeA, 10m).IsFailure);
        Assert.True(CouponCandidate.CreatePercentage(NewId(), "", storeA, 10m).IsFailure);
        Assert.True(CouponCandidate.CreatePercentage(NewId(), "C", Guid.Empty, 10m).IsFailure);
        Assert.True(CouponCandidate.CreatePercentage(NewId(), "C", storeA, 0m).IsFailure);
        Assert.True(CouponCandidate.CreatePercentage(NewId(), "C", storeA, 101m).IsFailure);
        Assert.True(CouponCandidate.CreatePercentage(NewId(), "C", storeA, 10m, maxDiscount: Money.Zero(Currency.Egp)).IsFailure);
        Assert.True(CouponCandidate.CreatePercentage(
            NewId(), "C", storeA, 10m,
            maxDiscount: Money.FromMinorUnits(100, Currency.Egp).Value,
            minimumBasket: Money.FromMinorUnits(100, Currency.Kwd).Value).IsFailure);

        Assert.True(CouponCandidate.CreateFixedAmount(NewId(), "F", storeA, Money.Zero(Currency.Egp)).IsFailure);
        Assert.True(CouponCandidate.CreateFixedAmount(
            NewId(), "F", storeA, Egp(50),
            minimumBasket: Money.FromMinorUnits(100, Currency.Kwd).Value).IsFailure);

        Assert.True(PricingGuardrails.Create(-1m).IsFailure);
        Assert.True(PricingGuardrails.Create(101m).IsFailure);
        Assert.True(PricingGuardrails.Create(70m).IsSuccess);
    }

    [Fact]
    public void PriceCart_CouponSpecificationFailureAndNoEligibleItems_ReturnsExactErrors()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeA = NewId();
        Guid storeB = NewId();
        Guid categoryId = NewId();
        SkuId skuA = NewSku();
        PriceList listA = CreatePricedList(storeA, categoryId, 0, clock, (skuA, "A-1", 50000, 0m));
        PricingPolicy policy = PricingPolicy.Create(0m, 0.10m).Value;

        // Coupon for another vendor -> no eligible items
        CouponCandidate otherStoreCoupon = CouponCandidate.CreatePercentage(NewId(), "OTHER", storeB, 10m).Value;
        Result<PriceSnapshot> noItems = PricingEngine.PriceCart(
            [new CartLineInput(skuA, 1)], [listA], policy, clock,
            new PricingPromotionsRequest(Coupons: [otherStoreCoupon]));
        Assert.True(noItems.IsFailure);
        Assert.Equal(PricingEngineErrors.CouponNoEligibleItems.Code, noItems.Error.Code);

        // Coupon with expired DateWindowSpecification -> returns spec error
        DateRange expiredWindow = DateRange.Create(BaseTime.AddDays(-10), BaseTime.AddDays(-1)).Value;
        CouponCandidate expiredCoupon = CouponCandidate.CreatePercentage(
            NewId(), "EXPIRED", storeA, 10m,
            specification: DateWindowSpecification.Create(expiredWindow).Value).Value;
        Result<PriceSnapshot> expired = PricingEngine.PriceCart(
            [new CartLineInput(skuA, 1)], [listA], policy, clock,
            new PricingPromotionsRequest(Coupons: [expiredCoupon]));
        Assert.True(expired.IsFailure);
        Assert.Equal(SpecificationErrors.OutsideDateWindow.Code, expired.Error.Code);

        // Invalid flash sale unit price or price floor currency
        Result<PriceSnapshot> invalidFlash = PricingEngine.PriceCart(
            [new CartLineInput(skuA, 1, IsFlashSale: true, FlashSaleUnitPrice: Money.Zero(Currency.Egp))],
            [listA], policy, clock);
        Assert.True(invalidFlash.IsFailure);
        Assert.Equal(PricingEngineErrors.InvalidFlashSalePrice.Code, invalidFlash.Error.Code);

        Result<PriceSnapshot> invalidFloor = PricingEngine.PriceCart(
            [new CartLineInput(skuA, 1, PriceFloor: Money.FromMinorUnits(100, Currency.Kwd).Value)],
            [listA], policy, clock);
        Assert.True(invalidFloor.IsFailure);
        Assert.Equal(PricingEngineErrors.InvalidPriceFloor.Code, invalidFloor.Error.Code);

        Result<PriceSnapshot> flashPriceWithoutFlag = PricingEngine.PriceCart(
            [new CartLineInput(skuA, 1, IsFlashSale: false, FlashSaleUnitPrice: Egp(400))],
            [listA], policy, clock);
        Assert.True(flashPriceWithoutFlag.IsFailure);
        Assert.Equal(PricingEngineErrors.InvalidFlashSalePrice.Code, flashPriceWithoutFlag.Error.Code);
    }

    [Fact]
    public void PriceCart_EdgeBranches_SpecsFiltersUnequalProRataStackableShippingAndFloorAbovePrice()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = NewId();
        Guid catA = NewId();
        Guid catB = NewId();
        SkuId sku1 = NewSku();
        SkuId sku2 = NewSku();

        PriceList list = PriceList.CreateDefault(storeId, Egp(50), clock).Value;
        list.EnsureDefaultEntry(sku1, catA, "S1", 0m, clock);
        list.SetPrice(sku1, Egp(500), null, clock);
        list.EnsureDefaultEntry(sku2, catB, "S2", 0m, clock);
        list.SetPrice(sku2, Egp(250), null, clock);

        PricingPolicy policy = PricingPolicy.Create(0m, 0.10m).Value;

        // 1. Unequal-weight pro-rata: 500 + 250 = 750, 100 minor units off -> 66 + 34 (remainder to last line)
        CouponCandidate oneEgp = CouponCandidate.CreateFixedAmount(NewId(), "1EGP", storeId, Money.FromMinorUnits(100, Currency.Egp).Value).Value;
        PriceSnapshot unequal = PricingEngine.PriceCart(
            [new CartLineInput(sku1, 1), new CartLineInput(sku2, 1)], [list], policy, clock,
            new PricingPromotionsRequest(Coupons: [oneEgp], Guardrails: PricingGuardrails.None)).Value;
        Assert.Equal(66, unequal.Lines[0].DiscountAmount.MinorUnits);
        Assert.Equal(34, unequal.Lines[1].DiscountAmount.MinorUnits);

        // 2. Promotion specification skip (expired item/basket/shipping) + FirstOrder + BuyerSegments + Stackable shipping clamped to fee
        DateRange expiredWindow = DateRange.Create(BaseTime.AddDays(-5), BaseTime.AddDays(-1)).Value;
        IPricingSpecification expiredSpec = DateWindowSpecification.Create(expiredWindow).Value;
        PromotionCandidate expiredItem = PromotionCandidate.Create(
            NewId(), storeId, "ExpiredItem", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            10, BaseTime.AddDays(-5), PercentageDiscount.Create(storeId, 50m).Value, specification: expiredSpec).Value;
        PromotionCandidate firstOrderItem = PromotionCandidate.Create(
            NewId(), storeId, "FirstOrder 10%", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            5, BaseTime.AddDays(-1), FirstOrderDiscount.Percentage(storeId, 10m).Value, allowsCouponStacking: true).Value;
        PromotionCandidate expiredBasket = PromotionCandidate.Create(
            NewId(), storeId, "ExpiredBasket", PromotionStage.Basket, PromotionStackingGroup.Exclusive,
            10, BaseTime.AddDays(-5), ThresholdDiscount.Create(storeId, Egp(100), Egp(50)).Value, specification: expiredSpec).Value;
        PromotionCandidate shipEx1 = PromotionCandidate.Create(
            NewId(), storeId, "Ship20", PromotionStage.Shipping, PromotionStackingGroup.Exclusive,
            1, BaseTime.AddDays(-1), FreeShippingDiscount.Create(storeId, Egp(100), maxShippingDiscount: Egp(20)).Value).Value;
        PromotionCandidate shipEx2 = PromotionCandidate.Create(
            NewId(), storeId, "Ship30", PromotionStage.Shipping, PromotionStackingGroup.Exclusive,
            1, BaseTime.AddDays(-1), FreeShippingDiscount.Create(storeId, Egp(100), maxShippingDiscount: Egp(30)).Value).Value;
        PromotionCandidate shipStack = PromotionCandidate.Create(
            NewId(), storeId, "ShipStack40", PromotionStage.Shipping, PromotionStackingGroup.Stackable,
            1, BaseTime.AddDays(-1), FreeShippingDiscount.Create(storeId, Egp(100), maxShippingDiscount: Egp(40)).Value).Value;
        PromotionCandidate shipExpired = PromotionCandidate.Create(
            NewId(), storeId, "ShipExpired", PromotionStage.Shipping, PromotionStackingGroup.Exclusive,
            99, BaseTime.AddDays(-5), FreeShippingDiscount.Create(storeId, Egp(100)).Value, specification: expiredSpec).Value;

        PriceSnapshot combined = PricingEngine.PriceCart(
            [new CartLineInput(sku1, 1), new CartLineInput(sku2, 1, PriceFloor: Egp(300))],
            [list], policy, clock,
            new PricingPromotionsRequest(
                Promotions: [expiredItem, firstOrderItem, expiredBasket, shipEx1, shipEx2, shipStack, shipExpired],
                IsFirstOrder: true,
                BuyerSegments: new HashSet<string> { "VIP" })).Value;

        // sku1: 500 - 50 (FirstOrder 10%) = 450; sku2: floor 300 > price 250 => 0 discount, net 250
        Assert.Equal(Egp(450), combined.Lines[0].NetAmount);
        Assert.Equal(Egp(250), combined.Lines[1].NetAmount);
        // Shipping: 30 (best exclusive) + 40 (stackable) clamped to 50 fee => 0 net shipping, 50 discount
        Assert.Equal(Money.Zero(Currency.Egp), combined.TotalShipping);
        Assert.Equal(Egp(50), combined.TotalShippingDiscount);

        // 3. Mixed coupon stacking: sku1 promo forbids coupon, sku2 promo allows coupon -> sku1 excluded, sku2 gets coupon
        PromotionCandidate noCouponSku1 = PromotionCandidate.Create(
            NewId(), storeId, "NoCouponSku1", PromotionStage.Item, PromotionStackingGroup.Exclusive,
            1, BaseTime.AddDays(-1), PercentageDiscount.Create(storeId, 10m, skuFilter: new HashSet<SkuId> { sku1 }).Value,
            allowsCouponStacking: false).Value;
        CouponCandidate catCoupon = CouponCandidate.CreatePercentage(
            NewId(), "CAT10", storeId, 10m, categoryFilter: new HashSet<Guid> { catA, catB }).Value;

        PriceSnapshot partialStack = PricingEngine.PriceCart(
            [new CartLineInput(sku1, 1), new CartLineInput(sku2, 1)], [list], policy, clock,
            new PricingPromotionsRequest(Promotions: [noCouponSku1], Coupons: [catCoupon])).Value;
        Assert.Equal(Egp(450), partialStack.Lines[0].NetAmount);
        Assert.Equal(Egp(225), partialStack.Lines[1].NetAmount);
        CouponLineExclusion stackExclusion = Assert.Single(partialStack.ExcludedCouponLines!);
        Assert.Equal(sku1, stackExclusion.SkuId);
        Assert.Equal(PricingEngineErrors.CouponStackingNotAllowed.Code, stackExclusion.Reason.Code);

        // 4. Coupon currency mismatch
        CouponCandidate kwdCoupon = CouponCandidate.CreateFixedAmount(NewId(), "KWD1", storeId, Money.FromMinorUnits(1000, Currency.Kwd).Value).Value;
        Result<PriceSnapshot> mismatch = PricingEngine.PriceCart(
            [new CartLineInput(sku1, 1)], [list], policy, clock,
            new PricingPromotionsRequest(Coupons: [kwdCoupon]));
        Assert.True(mismatch.IsFailure);
        Assert.Equal(DiscountErrors.CurrencyMismatch.Code, mismatch.Error.Code);

        // 5. Coupon explicitly allowing flash sale items + SkuFilter
        CouponCandidate flashAllowed = CouponCandidate.CreatePercentage(
            NewId(), "FLASHOK", storeId, 10m, skuFilter: new HashSet<SkuId> { sku1 }, allowFlashSaleItems: true).Value;
        PriceSnapshot flashApplied = PricingEngine.PriceCart(
            [new CartLineInput(sku1, 1, IsFlashSale: true, FlashSaleUnitPrice: Egp(400)), new CartLineInput(sku2, 1)],
            [list], policy, clock,
            new PricingPromotionsRequest(Coupons: [flashAllowed])).Value;
        Assert.Equal(Egp(360), flashApplied.Lines[0].NetAmount);
        Assert.Equal(Egp(250), flashApplied.Lines[1].NetAmount);
        Assert.Empty(flashApplied.ExcludedCouponLines!);
    }

    private static Guid NewId() => Guid.CreateVersion7(BaseTime);

    private static SkuId NewSku() => SkuId.From(Guid.CreateVersion7(BaseTime));

    private static Money Egp(decimal amount) => Money.FromMajorUnits(amount, Currency.Egp).Value;

    private static PriceList CreatePricedList(
        Guid storeId,
        Guid categoryId,
        long flatShippingMinorUnits,
        TimeProvider clock,
        params (SkuId SkuId, string SkuCode, long PriceMinorUnits, decimal TaxRate)[] items)
    {
        PriceList list = PriceList.CreateDefault(
            storeId,
            Money.FromMinorUnits(flatShippingMinorUnits, Currency.Egp).Value,
            clock).Value;

        foreach ((SkuId skuId, string skuCode, long priceMinorUnits, decimal taxRate) in items)
        {
            list.EnsureDefaultEntry(skuId, categoryId, skuCode, taxRate, clock);
            list.SetPrice(skuId, Money.FromMinorUnits(priceMinorUnits, Currency.Egp).Value, null, clock);
        }

        list.ClearDomainEvents();
        return list;
    }
}
