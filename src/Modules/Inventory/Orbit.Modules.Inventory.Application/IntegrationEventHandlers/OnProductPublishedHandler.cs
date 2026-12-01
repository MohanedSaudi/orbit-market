using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Application.IntegrationEventHandlers;

/// <summary>
/// Idempotently seeds default warehouse and zero-stock <see cref="StockItem"/> records when a Catalog product is published.
/// Runs inside the consumer host's single EF Core transaction alongside inbox deduplication.
/// </summary>
internal sealed class OnProductPublishedHandler(
    IWarehouseRepository warehouseRepository,
    IStockItemRepository stockItemRepository,
    TimeProvider timeProvider,
    ILogger<OnProductPublishedHandler> logger) : IIntegrationEventHandler<ProductPublishedIntegrationEvent>
{
    private const string DefaultWarehouseCode = "DEFAULT";
    private const string DefaultWarehouseName = "Default Warehouse";

    public async Task HandleAsync(
        ConsumeContext<ProductPublishedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ProductPublishedIntegrationEvent message = context.Message;
        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.on_product_published");
        activity?.SetTag("orbit.inventory.event_id", context.EventId);
        activity?.SetTag("orbit.inventory.product_id", message.ProductId);
        activity?.SetTag("orbit.inventory.store_id", message.StoreId);
        activity?.SetTag("orbit.inventory.variant_count", message.Variants.Count);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ProductPublished event contained an empty StoreId.");
        }

        if (message.Variants.Count == 0)
        {
            InventoryTelemetry.CatalogEventsProcessed.Add(
                1,
                new KeyValuePair<string, object?>("event_type", CatalogEventTypes.ProductPublished),
                new KeyValuePair<string, object?>("outcome", "empty_variants"));
            return;
        }

        Warehouse? warehouse = await warehouseRepository
            .GetDefaultByStoreIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        if (warehouse is null)
        {
            Result<Warehouse> createdWarehouse = Warehouse.Create(
                message.StoreId,
                DefaultWarehouseCode,
                DefaultWarehouseName,
                isDefault: true,
                timeProvider);

            if (createdWarehouse.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Cannot create default warehouse for store '{message.StoreId}': {createdWarehouse.Error.Code}.");
            }

            warehouse = createdWarehouse.Value;
            warehouseRepository.Add(warehouse);
        }

        int createdCount = 0;
        int reactivatedCount = 0;

        foreach (PublishedVariantItem variant in message.Variants)
        {
            if (variant.VariantId == Guid.Empty)
            {
                throw new NonRetryableIntegrationEventException(
                    $"ProductPublished event '{context.EventId}' contained an empty VariantId.");
            }

            SkuId skuId = SkuId.From(variant.VariantId);
            StockItem? existing = await stockItemRepository
                .GetBySkuIdAsync(skuId, warehouse.Id, cancellationToken)
                .ConfigureAwait(false);

            if (existing is not null)
            {
                if (!existing.IsActive)
                {
                    existing.Activate(timeProvider);
                    reactivatedCount++;
                }

                continue;
            }

            Result<StockItem> createdItem = StockItem.Create(
                message.StoreId,
                skuId,
                warehouse.Id,
                variant.Sku,
                Quantity.Zero,
                lowStockThreshold: 0,
                timeProvider);

            if (createdItem.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Cannot create stock item for SKU '{variant.VariantId}': {createdItem.Error.Code} ({createdItem.Error.Description}).");
            }

            stockItemRepository.Add(createdItem.Value);
            createdCount++;
        }

        InventoryTelemetry.CatalogEventsProcessed.Add(
            1,
            new KeyValuePair<string, object?>("event_type", CatalogEventTypes.ProductPublished),
            new KeyValuePair<string, object?>("outcome", "processed"));
        InventoryTelemetry.ProductPublishedProcessed(
            logger,
            context.EventId,
            message.ProductId,
            message.StoreId,
            createdCount,
            reactivatedCount);
    }
}
