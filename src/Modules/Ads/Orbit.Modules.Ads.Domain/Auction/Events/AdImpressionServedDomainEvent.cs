using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Domain.Auction.Events;

internal sealed record AdImpressionServedDomainEvent : DomainEvent
{
    public AdImpressionServedDomainEvent(
        Guid auctionId,
        CampaignId campaignId,
        Guid storeId,
        Guid productId,
        int slotPosition,
        Money clickPrice,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        AuctionId = auctionId;
        CampaignId = campaignId;
        StoreId = storeId;
        ProductId = productId;
        SlotPosition = slotPosition;
        ClickPrice = clickPrice;
    }

    public Guid AuctionId { get; }
    public CampaignId CampaignId { get; }
    public Guid StoreId { get; }
    public Guid ProductId { get; }
    public int SlotPosition { get; }
    public Money ClickPrice { get; }
}
