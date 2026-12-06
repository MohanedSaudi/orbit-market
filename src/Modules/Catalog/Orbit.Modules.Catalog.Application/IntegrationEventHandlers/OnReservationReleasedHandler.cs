using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.Application.IntegrationEventHandlers;

/// <summary>
/// Refreshes Catalog variant stock read copies when an Inventory reservation is released.
/// Uses <see cref="IInventoryApi"/> (1-hop Contracts call) to resolve released SKUs and authoritative available counts.
/// </summary>
internal sealed class OnReservationReleasedHandler(
    IInventoryApi inventoryApi,
    IListingReadCopyRepository readCopyRepository,
    IListingCacheInvalidator cacheInvalidator,
    ILogger<OnReservationReleasedHandler> logger,
    IConsumerPostCommitScheduler? postCommitScheduler = null) : IIntegrationEventHandler<ReservationReleasedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<ReservationReleasedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ReservationReleasedIntegrationEvent message = context.Message;
        using Activity? activity = ListingReadCopyTelemetry.ActivitySource.StartActivity("catalog.on_reservation_released");
        activity?.SetTag("orbit.catalog.event_id", context.EventId);
        activity?.SetTag("orbit.catalog.reservation_id", message.ReservationId);
        activity?.SetTag("orbit.catalog.aggregate_version", context.AggregateVersion);

        if (message.ReservationId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ReservationReleased event contained an empty ReservationId.");
        }

        ReservationDto? reservation = await inventoryApi
            .GetReservationAsync(message.ReservationId, cancellationToken)
            .ConfigureAwait(false);

        if (reservation is null || reservation.Lines.Count == 0)
        {
            ListingReadCopyTelemetry.ReadCopyConsumerEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", InventoryEventTypes.ReservationReleased),
                new KeyValuePair<string, object?>("outcome", "not_found"));
            ListingReadCopyTelemetry.ReservationNotFoundOnRelease(logger, context.EventId, message.ReservationId);
            return;
        }

        Guid[] skuIds = [.. reservation.Lines.Select(static l => l.SkuId).Distinct()];
        IReadOnlyList<StockItemDto> stockItems = await inventoryApi
            .GetStockBySkuIdsAsync(skuIds, cancellationToken)
            .ConfigureAwait(false);

        long incomingVersion = Math.Max(0, context.AggregateVersion);
        Dictionary<(Guid ProductId, Guid StoreId), Guid?> productsToInvalidate = [];

        foreach (IGrouping<Guid, StockItemDto> bySku in stockItems.Where(static s => s.IsActive).GroupBy(static s => s.SkuId))
        {
            Guid skuId = bySku.Key;
            Guid storeId = bySku.First().StoreId;
            int totalAvailable = bySku.Sum(static s => Math.Max(0, s.Available));

            ListingReadCopyUpdateResult result = await readCopyRepository
                .ApplyStockAvailabilityAsync(
                    skuId,
                    storeId,
                    totalAvailable,
                    incomingVersion,
                    cancellationToken)
                .ConfigureAwait(false);

            if (result.Status == ListingReadCopyUpdateStatus.IgnoredStale)
            {
                ListingReadCopyTelemetry.ReadCopyConsumerEvents.Add(
                    1,
                    new KeyValuePair<string, object?>("event_type", InventoryEventTypes.ReservationReleased),
                    new KeyValuePair<string, object?>("outcome", "ignored_stale"));
                ListingReadCopyTelemetry.StaleReadCopyEventIgnored(
                    logger,
                    InventoryEventTypes.ReservationReleased,
                    context.EventId,
                    skuId,
                    incomingVersion,
                    result.ExistingAggregateVersion);
                continue;
            }

            if (result.Status == ListingReadCopyUpdateStatus.Updated && result.ProductId is { } productId)
            {
                productsToInvalidate[(productId, result.StoreId ?? storeId)] = result.CategoryId;
                ListingReadCopyTelemetry.ReadCopyEventProcessed(
                    logger,
                    InventoryEventTypes.ReservationReleased,
                    context.EventId,
                    skuId,
                    productId,
                    "updated");
            }
        }

        foreach (((Guid productId, Guid storeId), Guid? categoryId) in productsToInvalidate)
        {
            await ListingCacheInvalidationHelper
                .ScheduleOrInvalidateAsync(
                    cacheInvalidator,
                    postCommitScheduler,
                    productId,
                    storeId,
                    categoryId,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (productsToInvalidate.Count > 0)
        {
            ListingReadCopyTelemetry.ReadCopyConsumerEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", InventoryEventTypes.ReservationReleased),
                new KeyValuePair<string, object?>("outcome", "updated"));
        }
    }
}
