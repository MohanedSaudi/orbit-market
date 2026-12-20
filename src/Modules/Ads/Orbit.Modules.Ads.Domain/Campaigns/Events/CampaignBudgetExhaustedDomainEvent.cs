using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Campaigns.Events;

internal sealed record CampaignBudgetExhaustedDomainEvent : DomainEvent
{
    public CampaignBudgetExhaustedDomainEvent(
        CampaignId campaignId,
        Guid storeId,
        DateOnly budgetDate,
        Money dailyLimit,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        CampaignId = campaignId;
        StoreId = storeId;
        BudgetDate = budgetDate;
        DailyLimit = dailyLimit;
    }

    public CampaignId CampaignId { get; }

    public Guid StoreId { get; }

    public DateOnly BudgetDate { get; }

    public Money DailyLimit { get; }
}
