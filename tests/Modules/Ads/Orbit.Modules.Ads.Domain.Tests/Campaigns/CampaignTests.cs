using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Campaigns.Events;

namespace Orbit.Modules.Ads.Domain.Tests.Campaigns;

public sealed class CampaignTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 6, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly BudgetDay = new(2026, 6, 1);

    private static TargetingRule CreateDefaultTargeting() =>
        TargetingRule.Create([Guid.CreateVersion7()], [], ["running shoes"]).Value;

    [Fact]
    public void BidCreate_WithZeroMoney_ReturnsNonPositiveBid()
    {
        Result<Bid> result = Bid.Create(Money.Zero(Currency.Egp));

        Assert.True(result.IsFailure);
        Assert.Equal(CampaignErrors.NonPositiveBid, result.Error);
    }

    [Fact]
    public void DailyBudgetCreate_WithZeroMoney_ReturnsNonPositiveDailyBudget()
    {
        Result<DailyBudget> result = DailyBudget.Create(Money.Zero(Currency.Egp), BudgetDay);

        Assert.True(result.IsFailure);
        Assert.Equal(CampaignErrors.NonPositiveDailyBudget, result.Error);
    }

    [Fact]
    public void Create_WithBidGreaterThanDailyBudget_Rejects()
    {
        FakeTimeProvider clock = new(BaseTime);
        Bid bid = Bid.Create(Money.FromMajorUnits(15m, Currency.Egp).Value).Value;
        DailyBudget budget = DailyBudget.Create(Money.FromMajorUnits(10m, Currency.Egp).Value, BudgetDay).Value;

        Result<Campaign> result = Campaign.Create(
            Guid.CreateVersion7(),
            "Summer Promo",
            bid,
            budget,
            CreateDefaultTargeting(),
            null,
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(CampaignErrors.BidExceedsDailyBudget, result.Error);
    }

    [Fact]
    public void Create_WithBidEqualToDailyBudget_Succeeds()
    {
        FakeTimeProvider clock = new(BaseTime);
        Money exactOneClick = Money.FromMajorUnits(10m, Currency.Egp).Value;
        Bid bid = Bid.Create(exactOneClick).Value;
        DailyBudget budget = DailyBudget.Create(exactOneClick, BudgetDay).Value;

        Result<Campaign> result = Campaign.Create(
            Guid.CreateVersion7(),
            "One-Click Campaign",
            bid,
            budget,
            CreateDefaultTargeting(),
            null,
            clock);

        Assert.True(result.IsSuccess);
        Assert.Equal(CampaignStatus.Draft, result.Value.Status);
        Assert.Single(result.Value.DomainEvents.OfType<CampaignCreatedDomainEvent>());
    }

    [Fact]
    public void Create_WithMismatchedBidAndBudgetCurrency_ReturnsCurrencyMismatch()
    {
        FakeTimeProvider clock = new(BaseTime);
        Bid bid = Bid.Create(Money.FromMajorUnits(2m, Currency.Usd).Value).Value;
        DailyBudget budget = DailyBudget.Create(Money.FromMajorUnits(100m, Currency.Egp).Value, BudgetDay).Value;

        Result<Campaign> result = Campaign.Create(
            Guid.CreateVersion7(),
            "Currency Mismatch",
            bid,
            budget,
            CreateDefaultTargeting(),
            null,
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(CampaignErrors.CurrencyMismatch, result.Error);
    }

    [Fact]
    public void TargetingRuleCreate_WhenEmpty_ReturnsInvalidTargeting()
    {
        Result<TargetingRule> result = TargetingRule.Create([], [], []);

        Assert.True(result.IsFailure);
        Assert.Equal(CampaignErrors.InvalidTargeting, result.Error);
    }

    [Fact]
    public void Lifecycle_ActivatePauseResume_TransitionsStatusAndRaisesEvents()
    {
        FakeTimeProvider clock = new(BaseTime);
        Bid bid = Bid.Create(Money.FromMajorUnits(5m, Currency.Egp).Value).Value;
        DailyBudget budget = DailyBudget.Create(Money.FromMajorUnits(50m, Currency.Egp).Value, BudgetDay).Value;
        Campaign campaign = Campaign.Create(
            Guid.CreateVersion7(),
            "Ramadan Deals",
            bid,
            budget,
            CreateDefaultTargeting(),
            null,
            clock).Value;
        campaign.ClearDomainEvents();

        Assert.True(campaign.Activate(clock).IsSuccess);
        Assert.Equal(CampaignStatus.Active, campaign.Status);
        Assert.Single(campaign.DomainEvents.OfType<CampaignActivatedDomainEvent>());
        campaign.ClearDomainEvents();

        Assert.True(campaign.Pause("Out of stock", clock).IsSuccess);
        Assert.Equal(CampaignStatus.Paused, campaign.Status);
        Assert.Equal("Out of stock", campaign.PauseReason);
        Assert.Single(campaign.DomainEvents.OfType<CampaignPausedDomainEvent>());
        campaign.ClearDomainEvents();

        Assert.True(campaign.Resume(clock).IsSuccess);
        Assert.Equal(CampaignStatus.Active, campaign.Status);
        Assert.Null(campaign.PauseReason);
        Assert.Single(campaign.DomainEvents.OfType<CampaignActivatedDomainEvent>());
    }

    [Fact]
    public void RecordClickSpend_ExhaustsDailyBudgetAndResetReactivates()
    {
        FakeTimeProvider clock = new(BaseTime);
        Bid bid = Bid.Create(Money.FromMajorUnits(5m, Currency.Egp).Value).Value;
        DailyBudget budget = DailyBudget.Create(Money.FromMajorUnits(10m, Currency.Egp).Value, BudgetDay).Value;
        Campaign campaign = Campaign.Create(
            Guid.CreateVersion7(),
            "Budget Cap Test",
            bid,
            budget,
            CreateDefaultTargeting(),
            null,
            clock).Value;
        campaign.Activate(clock);
        campaign.ClearDomainEvents();

        Result overBudget = campaign.RecordClickSpend(Money.FromMajorUnits(12m, Currency.Egp).Value, clock);
        Assert.True(overBudget.IsFailure);
        Assert.Equal(CampaignErrors.DailyBudgetExceeded, overBudget.Error);

        Result firstClick = campaign.RecordClickSpend(Money.FromMajorUnits(6m, Currency.Egp).Value, clock);
        Assert.True(firstClick.IsSuccess);
        Assert.Equal(CampaignStatus.Active, campaign.Status);

        Result secondClick = campaign.RecordClickSpend(Money.FromMajorUnits(4m, Currency.Egp).Value, clock);
        Assert.True(secondClick.IsSuccess);
        Assert.Equal(CampaignStatus.BudgetExhausted, campaign.Status);
        Assert.True(campaign.DailyBudget.IsExhausted);
        Assert.Single(campaign.DomainEvents.OfType<CampaignBudgetExhaustedDomainEvent>());

        campaign.ClearDomainEvents();
        clock.Advance(TimeSpan.FromDays(1));
        Result reset = campaign.ResetDailyBudget(BudgetDay.AddDays(1), clock);
        Assert.True(reset.IsSuccess);
        Assert.Equal(CampaignStatus.Active, campaign.Status);
        Assert.Equal(Money.Zero(Currency.Egp), campaign.DailyBudget.SpentToday);
        Assert.Single(campaign.DomainEvents.OfType<CampaignActivatedDomainEvent>());
    }

    [Fact]
    public void UpdateDailyBudget_WithNonPositiveLimit_Rejects()
    {
        FakeTimeProvider clock = new(BaseTime);
        Bid bid = Bid.Create(Money.FromMajorUnits(5m, Currency.Egp).Value).Value;
        DailyBudget budget = DailyBudget.Create(Money.FromMajorUnits(50m, Currency.Egp).Value, BudgetDay).Value;
        Campaign campaign = Campaign.Create(
            Guid.CreateVersion7(),
            "Update Test",
            bid,
            budget,
            CreateDefaultTargeting(),
            null,
            clock).Value;

        Result result = campaign.UpdateDailyBudget(Money.Zero(Currency.Egp), clock);

        Assert.True(result.IsFailure);
        Assert.Equal(CampaignErrors.NonPositiveDailyBudget, result.Error);

        Bid higherBid = Bid.Create(Money.FromMajorUnits(60m, Currency.Egp).Value).Value;
        Assert.Equal(CampaignErrors.BidExceedsDailyBudget, campaign.UpdateBid(higherBid, clock).Error);

        Bid validBid = Bid.Create(Money.FromMajorUnits(10m, Currency.Egp).Value).Value;
        Assert.True(campaign.UpdateBid(validBid, clock).IsSuccess);
        Assert.Equal(validBid, campaign.Bid);

        Assert.Equal(CampaignErrors.InvalidPauseReason, campaign.Pause("   ", clock).Error);
        Assert.Equal(CampaignErrors.InvalidStatusTransition, campaign.Resume(clock).Error);
    }

    [Fact]
    public void TargetingRuleCreate_NormalizesAndDeduplicatesKeywordsAndRejectsEmptyGuids()
    {
        Guid productId = Guid.CreateVersion7();
        Result<TargetingRule> valid = TargetingRule.Create(
            [productId, productId],
            [],
            ["  Running Shoes ", "running shoes", "SNEAKERS"]);

        Assert.True(valid.IsSuccess);
        Assert.Single(valid.Value.ProductIds);
        Assert.Equal(["running shoes", "sneakers"], valid.Value.Keywords);

        Result<TargetingRule> emptyGuid = TargetingRule.Create([Guid.Empty], [], []);
        Assert.Equal(CampaignErrors.InvalidTargeting, emptyGuid.Error);
    }
}
