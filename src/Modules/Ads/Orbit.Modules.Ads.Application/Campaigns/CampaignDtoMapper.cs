using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Application.Campaigns;

internal static class CampaignDtoMapper
{
    public static CampaignDto ToDto(Campaign campaign) => new(
        campaign.Id.Value,
        campaign.StoreId,
        campaign.Name,
        campaign.Status.ToString(),
        campaign.Bid.MaxCpcMinorUnits,
        campaign.DailyBudget.LimitMinorUnits,
        campaign.DailyBudget.SpentTodayMinorUnits,
        campaign.DailyBudget.Currency.Code,
        campaign.DailyBudget.BudgetDate,
        campaign.Schedule?.Start,
        campaign.Schedule?.End);
}
