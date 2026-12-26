using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Campaigns.UpdateCampaignControls;

internal sealed record UpdateCampaignControlsCommand(
    Guid StoreId,
    Guid CampaignId,
    long MaxCpcMinorUnits,
    long DailyBudgetLimitMinorUnits) : ICommand<CampaignDto>;
