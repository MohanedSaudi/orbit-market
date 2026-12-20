using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Campaigns.Events;

internal sealed record CampaignCreatedDomainEvent : DomainEvent
{
    public CampaignCreatedDomainEvent(
        CampaignId campaignId,
        Guid storeId,
        string name,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        CampaignId = campaignId;
        StoreId = storeId;
        Name = name;
    }

    public CampaignId CampaignId { get; }

    public Guid StoreId { get; }

    public string Name { get; }
}
