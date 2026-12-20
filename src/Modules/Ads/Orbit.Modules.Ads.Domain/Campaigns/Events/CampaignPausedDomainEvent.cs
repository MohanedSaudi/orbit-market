using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ads.Domain.Campaigns.Events;

internal sealed record CampaignPausedDomainEvent : DomainEvent
{
    public CampaignPausedDomainEvent(
        CampaignId campaignId,
        Guid storeId,
        string reason,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        CampaignId = campaignId;
        StoreId = storeId;
        Reason = reason;
    }

    public CampaignId CampaignId { get; }

    public Guid StoreId { get; }

    public string Reason { get; }
}
