using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Domain.Clicks.Events;

internal sealed record InvalidClickDiscardedDomainEvent : DomainEvent
{
    public InvalidClickDiscardedDomainEvent(
        AdClickId clickId,
        Guid auctionId,
        CampaignId campaignId,
        Guid storeId,
        Guid productId,
        string reason,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        ClickId = clickId;
        AuctionId = auctionId;
        CampaignId = campaignId;
        StoreId = storeId;
        ProductId = productId;
        Reason = reason;
    }

    public AdClickId ClickId { get; }

    public Guid AuctionId { get; }

    public CampaignId CampaignId { get; }

    public Guid StoreId { get; }

    public Guid ProductId { get; }

    public string Reason { get; }
}
