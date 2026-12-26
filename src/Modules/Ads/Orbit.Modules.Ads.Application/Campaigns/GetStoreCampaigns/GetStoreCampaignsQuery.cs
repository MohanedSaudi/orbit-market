using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Campaigns.GetStoreCampaigns;

internal sealed record GetStoreCampaignsQuery(Guid StoreId)
    : IQuery<IReadOnlyList<CampaignPerformanceDto>>;
