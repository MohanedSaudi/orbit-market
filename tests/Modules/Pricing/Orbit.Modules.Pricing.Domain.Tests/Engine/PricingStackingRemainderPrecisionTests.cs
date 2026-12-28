using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.Specifications;

namespace Orbit.Modules.Pricing.Domain.Tests.Engine;

public sealed class PricingStackingRemainderPrecisionTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Evaluate_IndivisibleNetAfterItemDiscount_PreservesExactNetAndTrueQuantityInBasketAndShippingStages()
    {
        Guid storeId = Guid.CreateVersion7();
        Guid categoryId = Guid.CreateVersion7();
        SkuId skuId = SkuId.From(Guid.CreateVersion7());

        // 3 units x 1000 = 3000 gross. Item fixed discount of 33/unit -> 99 off? Wait: use Percentage 3.33% or Threshold/Fixed to get remaining = 2900 (2900 % 3 == 2).
        // Using 10% on unitPrice 333 * qty 3 = 999 gross -> 10% = 100 off -> remaining = 899 (899 / 3 = 299 -> 299 * 3 = 897, losing 2 minor units!).
        Money unitPrice = Money.FromMinorUnits(333, Currency.Egp).Value;
        Quantity qty = Quantity.CreatePositive(3).Value;
        ResolvedCartLine line = new(skuId, storeId, categoryId, "SKU-PREC-1", qty, unitPrice, unitPrice.Multiply(qty).Value, 0m, false, null);

        // Stage 1 (Item): 10% off -> RoundBankers(99.9) = 100 minor units -> exact net remaining = 899 (indivisible by 3!)
        PromotionCandidate itemPromo = PromotionCandidate.Create(
            Guid.CreateVersion7(),
            storeId,
            "Item 10%",
            PromotionStage.Item,
            PromotionStackingGroup.Exclusive,
            10,
            BaseTime.AddDays(-1),
            PercentageDiscount.Create(storeId, 10m).Value).Value;

        // Stage 2 (Basket): requires MinimumBasket = 899 AND takes 100% of remaining via ThresholdDiscount at 899 (50 off)
        // With old integer truncation (899 / 3 = 299 -> 299 * 3 = 897), MinimumBasket(899) FAILS!
        PromotionCandidate basketPromo = PromotionCandidate.Create(
            Guid.CreateVersion7(),
            storeId,
            "Basket 50 off at 899+",
            PromotionStage.Basket,
            PromotionStackingGroup.Exclusive,
            10,
            BaseTime.AddDays(-1),
            ThresholdDiscount.Create(storeId, Money.FromMinorUnits(899, Currency.Egp).Value, Money.FromMinorUnits(50, Currency.Egp).Value).Value,
            MinimumBasketSpecification.Create(storeId, Money.FromMinorUnits(899, Currency.Egp).Value).Value).Value;

        // Stage 3 (Shipping): requires exact remaining subtotal >= 849 AND true Quantity >= 3 (via custom spec)
        QuantityAndSubtotalSpec shippingSpec = new(storeId, minQuantity: 3, minSubtotalMinorUnits: 849);
        PromotionCandidate shippingPromo = PromotionCandidate.Create(
            Guid.CreateVersion7(),
            storeId,
            "Free shipping for 3+ units >= 849",
            PromotionStage.Shipping,
            PromotionStackingGroup.Exclusive,
            10,
            BaseTime.AddDays(-1),
            FreeShippingDiscount.Create(storeId, Money.FromMinorUnits(849, Currency.Egp).Value).Value,
            shippingSpec).Value;

        Dictionary<Guid, Money> shipping = new() { [storeId] = Money.FromMinorUnits(500, Currency.Egp).Value };
        PricingPromotionsRequest request = new(Promotions: [itemPromo, basketPromo, shippingPromo]);

        Result<StackingEvaluation> result = PricingStackingPipeline.Evaluate([line], shipping, Currency.Egp, BaseTime, request);

        Assert.True(result.IsSuccess);
        Assert.Equal(150, result.Value.LineDiscounts[skuId]);
        Assert.Equal(500, result.Value.ShippingDiscounts[storeId]);
        Assert.Equal(3, shippingSpec.ObservedQuantity);
        Assert.Equal(849, shippingSpec.ObservedSubtotal);
    }

    private sealed class QuantityAndSubtotalSpec(Guid storeId, int minQuantity, long minSubtotalMinorUnits) : IPricingSpecification
    {
        public int ObservedQuantity { get; private set; }
        public long ObservedSubtotal { get; private set; }

        public Result Evaluate(PricingContext context)
        {
            ObservedQuantity = context.Lines.Where(l => l.StoreId == storeId).Sum(l => l.Quantity.Value);
            Result<Money> subtotal = context.VendorSubtotal(storeId);
            if (subtotal.IsFailure)
            {
                return subtotal.Error;
            }

            ObservedSubtotal = subtotal.Value.MinorUnits;
            return ObservedQuantity >= minQuantity && ObservedSubtotal >= minSubtotalMinorUnits
                ? Result.Success()
                : SpecificationErrors.MinimumBasketNotMet;
        }
    }
}
