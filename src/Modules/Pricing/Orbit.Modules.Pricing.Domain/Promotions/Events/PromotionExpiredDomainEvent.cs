using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Promotions.Events;

internal sealed record PromotionExpiredDomainEvent : DomainEvent
{
    public PromotionExpiredDomainEvent(
        PromotionId promotionId,
        Guid storeId,
        Guid? campaignId,
        string name,
        DateTimeOffset endedAt,
        IReadOnlyList<Guid> targetSkuIds,
        TimeProvider timeProvider)
        : base(timeProvider)
    {
        PromotionId = promotionId;
        StoreId = storeId;
        CampaignId = campaignId;
        Name = name;
        EndedAt = endedAt;
        TargetSkuIds = targetSkuIds;
    }

    public PromotionId PromotionId { get; }

    public Guid StoreId { get; }

    public Guid? CampaignId { get; }

    public string Name { get; }

    public DateTimeOffset EndedAt { get; }

    public IReadOnlyList<Guid> TargetSkuIds { get; }
}
