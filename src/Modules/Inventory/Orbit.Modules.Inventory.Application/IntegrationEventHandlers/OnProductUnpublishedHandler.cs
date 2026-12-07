using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Application.IntegrationEventHandlers;

/// <summary>
/// Deactivates <see cref="StockItem"/> records for unpublished product variants so new reservations are blocked.
/// </summary>
internal sealed class OnProductUnpublishedHandler(
    IStockItemRepository stockItemRepository,
    TimeProvider timeProvider,
    ILogger<OnProductUnpublishedHandler> logger) : IIntegrationEventHandler<ProductUnpublishedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<ProductUnpublishedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ProductUnpublishedIntegrationEvent message = context.Message;
        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.on_product_unpublished");
        activity?.SetTag("orbit.inventory.event_id", context.EventId);
        activity?.SetTag("orbit.inventory.product_id", message.ProductId);
        activity?.SetTag("orbit.inventory.store_id", message.StoreId);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ProductUnpublished event contained an empty StoreId.");
        }

        if (message.VariantIds.Count == 0)
        {
            InventoryTelemetry.CatalogEventsProcessed.Add(
                1,
                new KeyValuePair<string, object?>("event_type", CatalogEventTypes.ProductUnpublished),
                new KeyValuePair<string, object?>("outcome", "empty_variants"));
            return;
        }

        List<SkuId> skuIds = [];
        foreach (Guid variantId in message.VariantIds)
        {
            if (variantId != Guid.Empty)
            {
                skuIds.Add(SkuId.From(variantId));
            }
        }

        IReadOnlyList<StockItem> items = await stockItemRepository
            .GetBySkuIdsAsync(skuIds, cancellationToken)
            .ConfigureAwait(false);

        int deactivatedCount = 0;
        foreach (StockItem item in items)
        {
            if (item.StoreId == message.StoreId && item.IsActive)
            {
                item.Deactivate(timeProvider);
                deactivatedCount++;
            }
        }

        activity?.SetTag("orbit.inventory.deactivated_count", deactivatedCount);
        InventoryTelemetry.CatalogEventsProcessed.Add(
            1,
            new KeyValuePair<string, object?>("event_type", CatalogEventTypes.ProductUnpublished),
            new KeyValuePair<string, object?>("outcome", "processed"));
        InventoryTelemetry.ProductUnpublishedProcessed(
            logger,
            context.EventId,
            message.ProductId,
            message.StoreId,
            deactivatedCount);
    }
}
