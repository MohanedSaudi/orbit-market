using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Coupons.Events;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Domain.Tests.Coupons;

public sealed class CouponDomainTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CouponCap_Create_EnforcesPositiveGlobalCapAndPerUserLimit()
    {
        Result<CouponCap> valid = CouponCap.Create(globalCap: 1000, perUserLimit: 1);
        Assert.True(valid.IsSuccess);
        Assert.Equal(1000, valid.Value.GlobalCap);
        Assert.Equal(1, valid.Value.PerUserLimit);

        Result<CouponCap> unlimited = CouponCap.Create(globalCap: null, perUserLimit: 3);
        Assert.True(unlimited.IsSuccess);
        Assert.Null(unlimited.Value.GlobalCap);
        Assert.Equal(3, unlimited.Value.PerUserLimit);

        Assert.Equal(CouponErrors.InvalidCap, CouponCap.Create(globalCap: 0, perUserLimit: 1).Error);
        Assert.Equal(CouponErrors.InvalidCap, CouponCap.Create(globalCap: -5, perUserLimit: 1).Error);
        Assert.Equal(CouponErrors.InvalidCap, CouponCap.Create(globalCap: 10, perUserLimit: 0).Error);
        Assert.Equal(CouponErrors.InvalidCap, CouponCap.Create(globalCap: 2, perUserLimit: 5).Error);
    }

    [Fact]
    public void Coupon_CreatePercentage_NormalizesCodeAndEnforcesWindowAndCurrencyRules()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        DateRange window = DateRange.Create(BaseTime.AddHours(-1), BaseTime.AddHours(2)).Value;
        CouponCap cap = CouponCap.Create(1000, 1).Value;
        Money maxDiscount = Money.FromMinorUnits(20000, Currency.Egp).Value;
        Money minBasket = Money.FromMinorUnits(50000, Currency.Egp).Value;

        Result<Coupon> result = Coupon.CreatePercentage(
            storeId,
            "  save20 ",
            percentage: 20m,
            maxDiscount,
            minBasket,
            cap,
            window,
            clock);

        Assert.True(result.IsSuccess);
        Coupon coupon = result.Value;
        Assert.Equal("SAVE20", coupon.Code);
        Assert.Equal(CouponDiscountKind.Percentage, coupon.DiscountKind);
        Assert.Equal(20m, coupon.Percentage);
        Assert.Equal(0, coupon.UsedCount);
        Assert.True(coupon.IsActive);
        Assert.True(coupon.IsEffectiveAt(BaseTime));
        Assert.False(coupon.IsEffectiveAt(BaseTime.AddHours(3)));

        coupon.Deactivate(clock);
        Assert.False(coupon.IsActive);

        coupon.Activate(clock);
        Assert.True(coupon.IsActive);
    }

    [Fact]
    public void Coupon_CreateFixedAmount_RejectsInvalidInputsAndCurrencyMismatch()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        DateRange window = DateRange.Create(BaseTime.AddHours(-1), BaseTime.AddHours(2)).Value;
        CouponCap cap = CouponCap.Create(100, 1).Value;
        Money egpFixed = Money.FromMinorUnits(10000, Currency.Egp).Value;
        Money kwdMin = Money.FromMinorUnits(50000, Currency.Kwd).Value;

        Assert.Equal(
            CouponErrors.InvalidCode,
            Coupon.CreateFixedAmount(storeId, "   ", egpFixed, null, cap, window, clock).Error);

        Assert.Equal(
            CouponErrors.CurrencyMismatch,
            Coupon.CreateFixedAmount(storeId, "FIXED100", egpFixed, kwdMin, cap, window, clock).Error);

        Assert.Equal(
            CouponErrors.InvalidCoupon,
            Coupon.CreateFixedAmount(Guid.Empty, "FIXED100", egpFixed, null, cap, window, clock).Error);
    }

    [Fact]
    public void CouponRedemption_CreateAndRevert_RaiseDomainEventsAndPreventDoubleRevert()
    {
        FakeTimeProvider clock = new(BaseTime);
        CouponId couponId = CouponId.New(clock);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid buyerId = Guid.CreateVersion7(BaseTime);
        Guid orderGroupId = Guid.CreateVersion7(BaseTime);
        Money discount = Money.FromMinorUnits(20000, Currency.Egp).Value;

        Result<CouponRedemption> created = CouponRedemption.Create(
            couponId,
            storeId,
            "SAVE20",
            buyerId,
            orderGroupId,
            discount,
            clock);

        Assert.True(created.IsSuccess);
        CouponRedemption redemption = created.Value;
        Assert.Equal(CouponRedemptionStatus.Redeemed, redemption.Status);
        CouponRedeemedDomainEvent redeemedEvent = Assert.Single(redemption.DomainEvents.OfType<CouponRedeemedDomainEvent>());
        Assert.Equal(couponId, redeemedEvent.CouponId);
        Assert.Equal(orderGroupId, redeemedEvent.OrderGroupId);
        Assert.Equal(discount, redeemedEvent.DiscountAmount);

        redemption.ClearDomainEvents();
        clock.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(CouponErrors.InvalidRevertReason, redemption.Revert("   ", clock).Error);

        Result reverted = redemption.Revert("PaymentFailed: card_declined", clock);
        Assert.True(reverted.IsSuccess);
        Assert.Equal(CouponRedemptionStatus.Reverted, redemption.Status);
        Assert.Equal(BaseTime.AddMinutes(5), redemption.RevertedAt);
        Assert.Equal("PaymentFailed: card_declined", redemption.RevertReason);

        CouponRedemptionRevertedDomainEvent revertedEvent =
            Assert.Single(redemption.DomainEvents.OfType<CouponRedemptionRevertedDomainEvent>());
        Assert.Equal(redemption.Id, revertedEvent.RedemptionId);
        Assert.Equal(orderGroupId, revertedEvent.OrderGroupId);

        Result secondRevert = redemption.Revert("OrderCancelled", clock);
        Assert.True(secondRevert.IsFailure);
        Assert.Equal(CouponErrors.AlreadyReverted, secondRevert.Error);
    }

    [Fact]
    public void PromotionBudget_AndPromotionBudgetUsage_EnforceInvariantsAndRevertOnce()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        DateRange window = DateRange.Create(BaseTime.AddHours(-1), BaseTime.AddDays(1)).Value;
        Money totalBudget = Money.FromMinorUnits(500000, Currency.Egp).Value;

        Result<PromotionBudget> budgetResult = PromotionBudget.Create(totalBudget, Currency.Egp);
        Assert.True(budgetResult.IsSuccess);
        Assert.Equal(totalBudget, budgetResult.Value.RemainingBudget);
        Assert.False(budgetResult.Value.IsExhausted);

        Assert.Equal(
            PromotionErrors.InvalidBudget,
            PromotionBudget.Create(Money.Zero(Currency.Egp), Currency.Egp).Error);
        Assert.Equal(
            PromotionErrors.BudgetCurrencyMismatch,
            PromotionBudget.Create(Money.FromMinorUnits(1000, Currency.Kwd).Value, Currency.Egp).Error);

        Result<Promotion> promoResult = Promotion.Create(
            storeId,
            "Ramadan 2nd at 50%",
            PromotionStage.Item,
            PromotionStackingGroup.Exclusive,
            priority: 10,
            window,
            budgetResult.Value,
            allowsCouponStacking: true,
            clock);
        Assert.True(promoResult.IsSuccess);

        Result<PromotionBudgetUsage> usageResult = PromotionBudgetUsage.Create(
            promoResult.Value.Id,
            storeId,
            Guid.CreateVersion7(BaseTime),
            Guid.CreateVersion7(BaseTime),
            Money.FromMinorUnits(25000, Currency.Egp).Value,
            clock);
        Assert.True(usageResult.IsSuccess);
        Assert.Equal(PromotionBudgetUsageStatus.Reserved, usageResult.Value.Status);

        Result revert1 = usageResult.Value.Revert("OrderCancelled", clock);
        Assert.True(revert1.IsSuccess);
        Assert.Equal(PromotionBudgetUsageStatus.Reverted, usageResult.Value.Status);

        Result revert2 = usageResult.Value.Revert("OrderCancelled", clock);
        Assert.Equal(PromotionErrors.AlreadyReverted, revert2.Error);
    }
}
