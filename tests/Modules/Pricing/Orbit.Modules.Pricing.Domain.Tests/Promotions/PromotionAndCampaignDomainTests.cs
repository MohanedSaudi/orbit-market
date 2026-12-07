using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Coupons;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.Promotions;
using Orbit.Modules.Pricing.Domain.Promotions.Events;

namespace Orbit.Modules.Pricing.Domain.Tests.Promotions;

public sealed class PromotionAndCampaignDomainTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PromotionRule_Create_RejectsNonVendorFundingAndInvalidConfiguration()
    {
        Guid sku1 = Guid.CreateVersion7(BaseTime);

        Result<PromotionRule> platformFunded = PromotionRule.CreatePercentage(
            percentage: 20m,
            maxDiscount: null,
            minimumBasket: null,
            currency: Currency.Egp,
            funding: (DiscountFunding)99,
            targetSkuIds: [sku1]);

        Assert.True(platformFunded.IsFailure);
        Assert.Equal(PromotionErrors.PlatformSubsidyNotPermitted, platformFunded.Error);

        Result<PromotionRule> emptySku = PromotionRule.CreatePercentage(
            percentage: 20m,
            maxDiscount: null,
            minimumBasket: null,
            currency: Currency.Egp,
            funding: DiscountFunding.Vendor,
            targetSkuIds: [Guid.Empty]);

        Assert.True(emptySku.IsFailure);
        Assert.Equal(PromotionErrors.InvalidPromotion, emptySku.Error);

        Result<PromotionRule> valid = PromotionRule.CreateBuyXGetY(
            buyQuantity: 1,
            getQuantity: 1,
            getDiscountPercentage: 100m,
            currency: Currency.Egp,
            funding: DiscountFunding.Vendor,
            targetSkuIds: [sku1, sku1]);

        Assert.True(valid.IsSuccess);
        Assert.Single(valid.Value.TargetSkuIds);
        Assert.Equal(sku1, valid.Value.TargetSkuIds[0]);
        Assert.Equal(DiscountFunding.Vendor, valid.Value.Funding);
    }

    [Fact]
    public void PlatformCampaign_CreateAndValidateOptIn_EnforcesActiveWindowAndVendorFunding()
    {
        FakeTimeProvider clock = new(BaseTime);
        DateRange campaignWindow = DateRange.Create(BaseTime, BaseTime.AddDays(7)).Value;

        Result<PlatformCampaign> rejectedCampaign = PlatformCampaign.Create(
            "Winter Sale",
            "Platform-wide campaign",
            campaignWindow,
            funding: (DiscountFunding)1,
            clock);
        Assert.Equal(PromotionErrors.PlatformSubsidyNotPermitted, rejectedCampaign.Error);

        Result<PlatformCampaign> campaignResult = PlatformCampaign.Create(
            "Winter Sale",
            "Vendor-funded winter campaign",
            campaignWindow,
            DiscountFunding.Vendor,
            clock);
        Assert.True(campaignResult.IsSuccess);
        PlatformCampaign campaign = campaignResult.Value;

        DateRange insideWindow = DateRange.Create(BaseTime.AddHours(1), BaseTime.AddDays(5)).Value;
        Assert.True(campaign.ValidateOptIn(insideWindow, DiscountFunding.Vendor).IsSuccess);

        DateRange outsideWindow = DateRange.Create(BaseTime, BaseTime.AddDays(10)).Value;
        Assert.Equal(
            PromotionErrors.CampaignWindowExceeded,
            campaign.ValidateOptIn(outsideWindow, DiscountFunding.Vendor).Error);

        Assert.Equal(
            PromotionErrors.PlatformSubsidyNotPermitted,
            campaign.ValidateOptIn(insideWindow, (DiscountFunding)1).Error);

        campaign.Deactivate(clock);
        Assert.Equal(
            PromotionErrors.CampaignInactive,
            campaign.ValidateOptIn(insideWindow, DiscountFunding.Vendor).Error);
    }

    [Fact]
    public void Promotion_Expire_WhenEndDatePassed_DeactivatesAndRaisesDomainEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid skuId = Guid.CreateVersion7(BaseTime);
        PlatformCampaignId campaignId = PlatformCampaignId.New(clock);
        DateRange window = DateRange.Create(BaseTime, BaseTime.AddHours(4)).Value;
        PromotionBudget budget = PromotionBudget.Create(Money.FromMinorUnits(50000, Currency.Egp).Value, Currency.Egp).Value;
        PromotionRule rule = PromotionRule.CreatePercentage(
            15m,
            null,
            null,
            Currency.Egp,
            DiscountFunding.Vendor,
            [skuId]).Value;

        Promotion promotion = Promotion.Create(
            storeId,
            "Flash 15%",
            PromotionStage.Item,
            PromotionStackingGroup.Exclusive,
            priority: 1,
            window,
            budget,
            allowsCouponStacking: true,
            clock,
            rule,
            campaignId).Value;

        Result tooEarly = promotion.Expire(clock);
        Assert.True(tooEarly.IsFailure);
        Assert.Equal(PromotionErrors.NotExpiredYet, tooEarly.Error);
        Assert.True(promotion.IsActive);

        clock.Advance(TimeSpan.FromHours(4));
        Result expired = promotion.Expire(clock);

        Assert.True(expired.IsSuccess);
        Assert.False(promotion.IsActive);
        Assert.Equal(BaseTime.AddHours(4), promotion.ExpiredAt);

        PromotionExpiredDomainEvent domainEvent = Assert.Single(
            promotion.DomainEvents.OfType<PromotionExpiredDomainEvent>());
        Assert.Equal(promotion.Id, domainEvent.PromotionId);
        Assert.Equal(storeId, domainEvent.StoreId);
        Assert.Equal(campaignId.Value, domainEvent.CampaignId);
        Assert.Equal([skuId], domainEvent.TargetSkuIds);

        Result secondExpire = promotion.Expire(clock);
        Assert.True(secondExpire.IsFailure);
        Assert.Equal(PromotionErrors.AlreadyExpired, secondExpire.Error);
    }

    [Fact]
    public void Coupon_Update_UpdatesParametersWhilePreservingCodeAndStore()
    {
        FakeTimeProvider clock = new(BaseTime);
        Guid storeId = Guid.CreateVersion7(BaseTime);
        DateRange window = DateRange.Create(BaseTime, BaseTime.AddDays(3)).Value;
        CouponCap cap = CouponCap.Create(500, 1).Value;
        Coupon coupon = Coupon.CreatePercentage(
            storeId,
            "SAVE10",
            10m,
            Money.FromMinorUnits(10000, Currency.Egp).Value,
            Money.FromMinorUnits(30000, Currency.Egp).Value,
            cap,
            window,
            clock).Value;

        DateRange newWindow = DateRange.Create(BaseTime, BaseTime.AddDays(5)).Value;
        CouponCap newCap = CouponCap.Create(1000, 2).Value;
        Result updated = coupon.Update(
            percentage: 20m,
            fixedAmount: null,
            maxDiscount: Money.FromMinorUnits(20000, Currency.Egp).Value,
            minimumBasket: Money.FromMinorUnits(50000, Currency.Egp).Value,
            newCap,
            newWindow,
            isStackable: false,
            allowFlashSaleItems: false,
            clock);

        Assert.True(updated.IsSuccess);
        Assert.Equal(20m, coupon.Percentage);
        Assert.Equal(1000, coupon.Cap.GlobalCap);
        Assert.Equal(2, coupon.Cap.PerUserLimit);
        Assert.False(coupon.IsStackable);
    }
}
