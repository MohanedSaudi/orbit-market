using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ads.Application.IntegrationEventHandlers;

internal sealed class OnProductUnpublishedPauseCampaignsHandler(
    ICampaignRepository campaignRepository,
    TimeProvider timeProvider,
    ILogger<OnProductUnpublishedPauseCampaignsHandler> logger)
    : IIntegrationEventHandler<ProductUnpublishedIntegrationEvent>
{
    internal const string PauseReason = "Product unpublished";

    public async Task HandleAsync(
        ConsumeContext<ProductUnpublishedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ProductUnpublishedIntegrationEvent message = context.Message;
        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.eligibility.on_product_unpublished");
        activity?.SetTag("orbit.ads.event_id", context.EventId);
        activity?.SetTag("orbit.ads.store_id", message.StoreId);
        activity?.SetTag("orbit.ads.product_id", message.ProductId);

        if (message.StoreId == Guid.Empty || message.ProductId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ProductUnpublished event contained an empty StoreId or ProductId.");
        }

        IReadOnlyList<Campaign> campaigns = await campaignRepository
            .GetActiveTargetingProductAsync(message.StoreId, message.ProductId, cancellationToken)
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
                new KeyValuePair<string, object?>("reason", "product_unpublished"));
            AdsTelemetry.CampaignsPausedOnProductUnpublished(logger, pausedCount, message.StoreId, message.ProductId, context.EventId);
        }
    }
}
