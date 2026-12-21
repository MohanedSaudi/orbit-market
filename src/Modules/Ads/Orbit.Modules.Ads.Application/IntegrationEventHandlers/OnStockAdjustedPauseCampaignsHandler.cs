using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Catalog.Contracts;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ads.Application.IntegrationEventHandlers;

internal sealed class OnStockAdjustedPauseCampaignsHandler(
    ICampaignRepository campaignRepository,
    ICatalogApi catalogApi,
    TimeProvider timeProvider,
    ILogger<OnStockAdjustedPauseCampaignsHandler> logger)
    : IIntegrationEventHandler<StockAdjustedIntegrationEvent>
{
    internal const string PauseReason = "Out of stock";

    public async Task HandleAsync(
        ConsumeContext<StockAdjustedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        StockAdjustedIntegrationEvent message = context.Message;
        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.eligibility.on_stock_adjusted");
        activity?.SetTag("orbit.ads.event_id", context.EventId);
        activity?.SetTag("orbit.ads.store_id", message.StoreId);
        activity?.SetTag("orbit.ads.sku_id", message.SkuId);

        if (message.StoreId == Guid.Empty || message.SkuId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("StockAdjusted event contained an empty StoreId or SkuId.");
        }

        if (message.AvailableAfter > 0)
        {
            return;
        }

        VariantSummaryDto? variant = await catalogApi
            .GetVariantAsync(message.SkuId, cancellationToken)
            .ConfigureAwait(false);
        if (variant is null || variant.ProductId == Guid.Empty)
        {
            AdsTelemetry.StockOutVariantNotFound(logger, context.EventId, message.SkuId, message.StoreId);
            return;
        }

        IReadOnlyList<Campaign> campaigns = await campaignRepository
            .GetActiveTargetingProductAsync(message.StoreId, variant.ProductId, cancellationToken)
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
                new KeyValuePair<string, object?>("reason", "stock_out"));
            AdsTelemetry.CampaignsPausedOnStockOut(logger, pausedCount, message.StoreId, variant.ProductId, context.EventId);
        }
    }
}
