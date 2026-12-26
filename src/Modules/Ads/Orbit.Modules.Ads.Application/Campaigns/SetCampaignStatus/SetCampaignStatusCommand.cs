using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Campaigns.SetCampaignStatus;

internal sealed record SetCampaignStatusCommand(
    Guid StoreId,
    Guid CampaignId,
    string Status,
    string? Reason = null) : ICommand<CampaignDto>;
