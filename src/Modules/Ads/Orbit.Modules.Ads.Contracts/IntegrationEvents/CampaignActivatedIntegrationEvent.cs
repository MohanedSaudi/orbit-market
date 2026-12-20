namespace Orbit.Modules.Ads.Contracts.IntegrationEvents;

public sealed record CampaignActivatedIntegrationEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid CampaignId,
    Guid StoreId);
