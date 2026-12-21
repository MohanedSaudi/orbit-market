using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ads.Application.IntegrationEventHandlers;

internal sealed class OnVendorSuspendedPauseCampaignsHandler(
    ICampaignRepository campaignRepository,
    TimeProvider timeProvider,
    ILogger<OnVendorSuspendedPauseCampaignsHandler> logger)
    : IIntegrationEventHandler<VendorSuspendedIntegrationEvent>
{
    internal const string PauseReason = "Vendor suspended";

    public async Task HandleAsync(
        ConsumeContext<VendorSuspendedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        VendorSuspendedIntegrationEvent message = context.Message;
        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.eligibility.on_vendor_suspended");
        activity?.SetTag("orbit.ads.event_id", context.EventId);
        activity?.SetTag("orbit.ads.store_id", message.StoreId);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("VendorSuspended event contained an empty StoreId.");
        }

        IReadOnlyList<Campaign> campaigns = await campaignRepository
            .GetActiveByStoreIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        int pausedCount = 0;
        foreach (Campaign campaign in campaigns)
        {
            if (campaign.Status is CampaignStatus.Paused or CampaignStatus.Ended)
            {
                continue;
            }

            Result paused = campaign.Pause(PauseReason, timeProvider);
            if (paused.IsSuccess)
            {
                pausedCount++;
            }
        }

        activity?.SetTag("orbit.ads.campaigns_paused", pausedCount);
        if (pausedCount > 0)
        {
            AdsTelemetry.CampaignsAutoPaused.Add(
                pausedCount,
                new KeyValuePair<string, object?>("reason", "vendor_suspended"));
            AdsTelemetry.CampaignsPausedOnVendorSuspended(logger, pausedCount, message.StoreId, context.EventId);
        }
    }
}
