using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ads.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Campaigns.CreateCampaign;

internal sealed record CreateCampaignCommand(
    Guid StoreId,
    string Name,
    long MaxCpcMinorUnits,
    long DailyBudgetLimitMinorUnits,
    string CurrencyCode,
    Guid? TargetProductId,
    DateTimeOffset? ScheduleStartsAt,
    DateTimeOffset? ScheduleEndsAt,
    IReadOnlyList<Guid>? CategoryIds = null,
    IReadOnlyList<string>? Keywords = null) : ICommand<CampaignDto>;
