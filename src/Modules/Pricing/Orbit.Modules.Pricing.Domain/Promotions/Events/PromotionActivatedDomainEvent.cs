using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Promotions.Events;

internal sealed record PromotionActivatedDomainEvent : DomainEvent
{
    public PromotionActivatedDomainEvent(
        PromotionId promotionId,
        Guid storeId,
        Guid? campaignId,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        PromotionId = promotionId;
        StoreId = storeId;
        CampaignId = campaignId;
    }

    public PromotionId PromotionId { get; }

    public Guid StoreId { get; }

    public Guid? CampaignId { get; }
}
