using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.Application.IntegrationEventHandlers;

internal sealed class OnStockAdjustedHandler(
    IListingReadCopyRepository readCopyRepository,
    IListingCacheInvalidator cacheInvalidator,
    ILogger<OnStockAdjustedHandler> logger,
    IConsumerPostCommitScheduler? postCommitScheduler = null) : IIntegrationEventHandler<StockAdjustedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<StockAdjustedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        StockAdjustedIntegrationEvent message = context.Message;
        using Activity? activity = ListingReadCopyTelemetry.ActivitySource.StartActivity("catalog.on_stock_adjusted");
        activity?.SetTag("orbit.catalog.event_id", context.EventId);
        activity?.SetTag("orbit.catalog.sku_id", message.SkuId);
        activity?.SetTag("orbit.catalog.store_id", message.StoreId);
        activity?.SetTag("orbit.catalog.aggregate_version", context.AggregateVersion);

        if (message.SkuId == Guid.Empty || message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("StockAdjusted event contained an empty SkuId or StoreId.");
        }

        long incomingVersion = Math.Max(0, context.AggregateVersion);
        int availableAfter = Math.Max(0, message.AvailableAfter);

        ListingReadCopyUpdateResult result = await readCopyRepository
            .ApplyStockAvailabilityAsync(
                message.SkuId,
                message.StoreId,
                availableAfter,
                incomingVersion,
                cancellationToken)
            .ConfigureAwait(false);

        if (result.Status == ListingReadCopyUpdateStatus.IgnoredStale)
        {
            ListingReadCopyTelemetry.ReadCopyConsumerEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", InventoryEventTypes.StockAdjusted),
                new KeyValuePair<string, object?>("outcome", "ignored_stale"));
            ListingReadCopyTelemetry.StaleReadCopyEventIgnored(
                logger,
                InventoryEventTypes.StockAdjusted,
                context.EventId,
                message.SkuId,
                incomingVersion,
                result.ExistingAggregateVersion);
            return;
        }

        if (result.Status == ListingReadCopyUpdateStatus.NotFound || result.ProductId is not { } productId)
        {
            ListingReadCopyTelemetry.ReadCopyConsumerEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", InventoryEventTypes.StockAdjusted),
                new KeyValuePair<string, object?>("outcome", "not_found"));
            ListingReadCopyTelemetry.ReadCopyEventProcessed(
                logger,
                InventoryEventTypes.StockAdjusted,
                context.EventId,
                message.SkuId,
                productId: null,
                "not_found");
            return;
        }

        await ListingCacheInvalidationHelper
            .ScheduleOrInvalidateAsync(
                cacheInvalidator,
                postCommitScheduler,
                productId,
                result.StoreId ?? message.StoreId,
                result.CategoryId,
                cancellationToken)
            .ConfigureAwait(false);

        ListingReadCopyTelemetry.ReadCopyConsumerEvents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", InventoryEventTypes.StockAdjusted),
            new KeyValuePair<string, object?>("outcome", "updated"));
        ListingReadCopyTelemetry.ReadCopyEventProcessed(
            logger,
            InventoryEventTypes.StockAdjusted,
            context.EventId,
            message.SkuId,
            productId,
            "updated");
    }
}
