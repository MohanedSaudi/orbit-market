using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Application.Campaigns.UpdateCampaignControls;

internal sealed class UpdateCampaignControlsCommandHandler(
    ICampaignRepository campaignRepository,
    IAdsUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<UpdateCampaignControlsCommandHandler> logger)
    : ICommandHandler<UpdateCampaignControlsCommand, CampaignDto>
{
    public async Task<Result<CampaignDto>> HandleAsync(
        UpdateCampaignControlsCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.campaigns.update_controls");
        activity?.SetTag("orbit.ads.store_id", request.StoreId);
        activity?.SetTag("orbit.ads.campaign_id", request.CampaignId);

        Campaign? campaign = await campaignRepository
            .GetByIdAsync(CampaignId.From(request.CampaignId), cancellationToken)
            .ConfigureAwait(false);

        if (campaign is null || campaign.StoreId != request.StoreId)
        {
            return CampaignErrors.NotFound;
        }

        if (request.DailyBudgetLimitMinorUnits < campaign.DailyBudget.SpentTodayMinorUnits)
        {
            return CampaignErrors.DailyBudgetExceeded;
        }

        Currency currency = campaign.DailyBudget.Currency;
        Result<Money> newBidMoney = Money.FromMinorUnits(request.MaxCpcMinorUnits, currency);
        if (newBidMoney.IsFailure)
        {
            return CampaignErrors.NonPositiveBid;
        }

        Result<Bid> newBidResult = Bid.Create(newBidMoney.Value);
        if (newBidResult.IsFailure)
        {
            return newBidResult.Error;
        }

        Result<Money> newBudgetMoney = Money.FromMinorUnits(request.DailyBudgetLimitMinorUnits, currency);
        if (newBudgetMoney.IsFailure)
        {
            return CampaignErrors.NonPositiveDailyBudget;
        }

        // Order updates so raising both bid and budget, or lowering both together, never violates bid <= dailyBudget mid-step.
        Result updateResult;
        if (request.DailyBudgetLimitMinorUnits >= campaign.DailyBudget.LimitMinorUnits)
        {
            updateResult = campaign.UpdateDailyBudget(newBudgetMoney.Value, timeProvider);
            if (updateResult.IsSuccess)
            {
                updateResult = campaign.UpdateBid(newBidResult.Value, timeProvider);
            }
        }
        else
        {
            updateResult = campaign.UpdateBid(newBidResult.Value, timeProvider);
            if (updateResult.IsSuccess)
            {
                updateResult = campaign.UpdateDailyBudget(newBudgetMoney.Value, timeProvider);
            }
        }

        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        Result flush = await unitOfWork.FlushChangesAsync(cancellationToken).ConfigureAwait(false);
        if (flush.IsFailure)
        {
            return flush.Error;
        }

        AdsTelemetry.CampaignsControlsUpdated.Add(1);
        AdsTelemetry.CampaignControlsUpdated(
            logger,
            campaign.Id.Value,
            campaign.StoreId,
            campaign.Bid.MaxCpcMinorUnits,
            campaign.DailyBudget.LimitMinorUnits);

        return Result.Success(CampaignDtoMapper.ToDto(campaign));
    }
}
