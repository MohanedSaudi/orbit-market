using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Campaigns.Events;

internal sealed record CampaignActivatedDomainEvent : DomainEvent
{
    public CampaignActivatedDomainEvent(
        CampaignId campaignId,
        Guid storeId,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        CampaignId = campaignId;
        StoreId = storeId;
    }

    public CampaignId CampaignId { get; }

    public Guid StoreId { get; }
}
