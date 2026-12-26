using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Ads.Application.Campaigns.CreateCampaign;

internal sealed class CreateCampaignCommandHandler(
    IVendorsApi vendorsApi,
    ICampaignRepository campaignRepository,
    IAdsUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<CreateCampaignCommandHandler> logger)
    : ICommandHandler<CreateCampaignCommand, CampaignDto>
{
    public async Task<Result<CampaignDto>> HandleAsync(
        CreateCampaignCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.campaigns.create");
        activity?.SetTag("orbit.ads.store_id", request.StoreId);

        bool isActive = await vendorsApi.IsStoreActiveAsync(request.StoreId, cancellationToken).ConfigureAwait(false);
        if (!isActive)
        {
            return CampaignErrors.StoreNotActive;
        }

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Result<Money> maxCpcMoney = Money.FromMinorUnits(request.MaxCpcMinorUnits, currencyResult.Value);
        if (maxCpcMoney.IsFailure)
        {
            return CampaignErrors.NonPositiveBid;
        }

        Result<Bid> bidResult = Bid.Create(maxCpcMoney.Value);
        if (bidResult.IsFailure)
        {
            return bidResult.Error;
        }

        Result<Money> dailyLimitMoney = Money.FromMinorUnits(request.DailyBudgetLimitMinorUnits, currencyResult.Value);
        if (dailyLimitMoney.IsFailure)
        {
            return CampaignErrors.NonPositiveDailyBudget;
        }

        DateOnly today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        Result<DailyBudget> budgetResult = DailyBudget.Create(dailyLimitMoney.Value, today);
        if (budgetResult.IsFailure)
        {
            return budgetResult.Error;
        }

        Guid[] productIds = request.TargetProductId.HasValue && request.TargetProductId.Value != Guid.Empty
            ? [request.TargetProductId.Value]
            : [];
        IReadOnlyList<Guid> categoryIds = request.CategoryIds ?? [];
        IReadOnlyList<string> keywords = request.Keywords ?? [];

        Result<TargetingRule> targetingResult = TargetingRule.Create(productIds, categoryIds, keywords);
        if (targetingResult.IsFailure)
        {
            return targetingResult.Error;
        }

        DateRange? schedule = null;
        if (request.ScheduleStartsAt.HasValue || request.ScheduleEndsAt.HasValue)
        {
            if (!request.ScheduleStartsAt.HasValue || !request.ScheduleEndsAt.HasValue)
            {
                return Error.Validation(
                    "Ads.Campaign.InvalidSchedule",
                    "Both ScheduleStartsAt and ScheduleEndsAt must be provided together.");
            }

            Result<DateRange> scheduleResult = DateRange.Create(
                request.ScheduleStartsAt.Value.ToUniversalTime(),
                request.ScheduleEndsAt.Value.ToUniversalTime());
            if (scheduleResult.IsFailure)
            {
                return scheduleResult.Error;
            }

            schedule = scheduleResult.Value;
        }

        Result<Campaign> campaignResult = Campaign.Create(
            request.StoreId,
            request.Name,
            bidResult.Value,
            budgetResult.Value,
            targetingResult.Value,
            schedule,
            timeProvider);
        if (campaignResult.IsFailure)
        {
            return campaignResult.Error;
        }

        Campaign campaign = campaignResult.Value;
        await campaignRepository.AddAsync(campaign, cancellationToken).ConfigureAwait(false);

        Result flush = await unitOfWork.FlushChangesAsync(cancellationToken).ConfigureAwait(false);
        if (flush.IsFailure)
        {
            return flush.Error;
        }

        AdsTelemetry.CampaignsCreated.Add(1, new KeyValuePair<string, object?>("currency", currencyResult.Value.Code));
        AdsTelemetry.CampaignCreated(
            logger,
            campaign.Id.Value,
            campaign.StoreId,
            campaign.Bid.MaxCpcMinorUnits,
            campaign.DailyBudget.LimitMinorUnits,
            campaign.DailyBudget.Currency.Code);

        activity?.SetTag("orbit.ads.campaign_id", campaign.Id.Value);
        return Result.Success(CampaignDtoMapper.ToDto(campaign));
    }
}
