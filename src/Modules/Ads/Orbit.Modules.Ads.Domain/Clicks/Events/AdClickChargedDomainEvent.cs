using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Domain.Clicks.Events;

internal sealed record AdClickChargedDomainEvent : DomainEvent
{
    public AdClickChargedDomainEvent(
        AdClickId clickId,
        Guid auctionId,
        CampaignId campaignId,
        Guid storeId,
        Guid productId,
        int slotPosition,
        Money chargedAmount,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        ClickId = clickId;
        AuctionId = auctionId;
        CampaignId = campaignId;
        StoreId = storeId;
        ProductId = productId;
        SlotPosition = slotPosition;
        ChargedAmount = chargedAmount;
    }

    public AdClickId ClickId { get; }

    public Guid AuctionId { get; }

    public CampaignId CampaignId { get; }

    public Guid StoreId { get; }

    public Guid ProductId { get; }

    public int SlotPosition { get; }

    public Money ChargedAmount { get; }
}
