using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Application.Campaigns.SetCampaignStatus;

internal sealed class SetCampaignStatusCommandHandler(
    ICampaignRepository campaignRepository,
    IAdsUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<SetCampaignStatusCommandHandler> logger)
    : ICommandHandler<SetCampaignStatusCommand, CampaignDto>
{
    private const string DefaultPauseReason = "Paused by vendor";

    public async Task<Result<CampaignDto>> HandleAsync(
        SetCampaignStatusCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.campaigns.set_status");
        activity?.SetTag("orbit.ads.store_id", request.StoreId);
        activity?.SetTag("orbit.ads.campaign_id", request.CampaignId);
        activity?.SetTag("orbit.ads.target_status", request.Status);

        Campaign? campaign = await campaignRepository
            .GetByIdAsync(CampaignId.From(request.CampaignId), cancellationToken)
            .ConfigureAwait(false);

        if (campaign is null || campaign.StoreId != request.StoreId)
        {
            return CampaignErrors.NotFound;
        }

        string normalizedStatus = (request.Status ?? string.Empty).Trim();
        Result transition;
        if (string.Equals(normalizedStatus, nameof(CampaignStatus.Active), StringComparison.OrdinalIgnoreCase))
        {
            transition = campaign.Status == CampaignStatus.Paused
                ? campaign.Resume(timeProvider)
                : campaign.Activate(timeProvider);
        }
        else if (string.Equals(normalizedStatus, nameof(CampaignStatus.Paused), StringComparison.OrdinalIgnoreCase))
        {
            string reason = string.IsNullOrWhiteSpace(request.Reason)
                ? DefaultPauseReason
                : request.Reason.Trim();
            transition = campaign.Pause(reason, timeProvider);
        }
        else
        {
            return CampaignErrors.InvalidStatusTransition;
        }

        if (transition.IsFailure)
        {
            return transition.Error;
        }

        Result flush = await unitOfWork.FlushChangesAsync(cancellationToken).ConfigureAwait(false);
        if (flush.IsFailure)
        {
            return flush.Error;
        }

        string statusText = campaign.Status.ToString();
        AdsTelemetry.CampaignsStatusChanged.Add(1, new KeyValuePair<string, object?>("status", statusText));
        AdsTelemetry.CampaignStatusChanged(logger, campaign.Id.Value, campaign.StoreId, statusText);

        return Result.Success(CampaignDtoMapper.ToDto(campaign));
    }
}
