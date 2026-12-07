namespace Orbit.Modules.Pricing.Contracts.IntegrationEvents;

public sealed record PromotionExpiredIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid PromotionId,
    Guid StoreId,
    Guid? CampaignId,
    string Name,
    DateTimeOffset EndedAt,
    IReadOnlyList<Guid> TargetSkuIds);
