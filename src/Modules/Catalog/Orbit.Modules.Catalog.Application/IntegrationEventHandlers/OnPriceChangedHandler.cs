using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.Application.IntegrationEventHandlers;

internal sealed class OnPriceChangedHandler(
    IListingReadCopyRepository readCopyRepository,
    IListingCacheInvalidator cacheInvalidator,
    ILogger<OnPriceChangedHandler> logger,
    IConsumerPostCommitScheduler? postCommitScheduler = null) : IIntegrationEventHandler<PriceChangedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<PriceChangedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        PriceChangedIntegrationEvent message = context.Message;
        using Activity? activity = ListingReadCopyTelemetry.ActivitySource.StartActivity("catalog.on_price_changed");
        activity?.SetTag("orbit.catalog.event_id", context.EventId);
        activity?.SetTag("orbit.catalog.sku_id", message.SkuId);
        activity?.SetTag("orbit.catalog.store_id", message.StoreId);
        activity?.SetTag("orbit.catalog.aggregate_version", context.AggregateVersion);

        if (message.SkuId == Guid.Empty || message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("PriceChanged event contained an empty SkuId or StoreId.");
        }

        if (message.NewUnitPriceMinorUnits < 0)
        {
            throw new NonRetryableIntegrationEventException("PriceChanged event contained a negative unit price.");
        }

        string normalizedCurrency = message.CurrencyCode?.Trim().ToUpperInvariant() ?? string.Empty;
        if (normalizedCurrency.Length != 3)
        {
            throw new NonRetryableIntegrationEventException(
                $"PriceChanged event contained an invalid currency code '{message.CurrencyCode}'.");
        }

        long incomingVersion = Math.Max(0, context.AggregateVersion);
        ListingReadCopyUpdateResult result = await readCopyRepository
            .ApplyPriceChangeAsync(
                message.SkuId,
                message.StoreId,
                message.NewUnitPriceMinorUnits,
                normalizedCurrency,
                incomingVersion,
                cancellationToken)
            .ConfigureAwait(false);

        if (result.Status == ListingReadCopyUpdateStatus.IgnoredStale)
        {
            ListingReadCopyTelemetry.ReadCopyConsumerEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", PricingEventTypes.PriceChanged),
                new KeyValuePair<string, object?>("outcome", "ignored_stale"));
            ListingReadCopyTelemetry.StaleReadCopyEventIgnored(
                logger,
                PricingEventTypes.PriceChanged,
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
                new KeyValuePair<string, object?>("event_type", PricingEventTypes.PriceChanged),
                new KeyValuePair<string, object?>("outcome", "not_found"));
            ListingReadCopyTelemetry.ReadCopyEventProcessed(
                logger,
                PricingEventTypes.PriceChanged,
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
            new KeyValuePair<string, object?>("event_type", PricingEventTypes.PriceChanged),
            new KeyValuePair<string, object?>("outcome", "updated"));
        ListingReadCopyTelemetry.ReadCopyEventProcessed(
            logger,
            PricingEventTypes.PriceChanged,
            context.EventId,
            message.SkuId,
            productId,
            "updated");
    }
}
