using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Abstractions;
using Orbit.Modules.Catalog.Application.Categories;
using Orbit.Modules.Catalog.Application.StoreCopies;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Domain.Products;
using Orbit.Modules.Catalog.Domain.Products.Events;
using Orbit.Modules.Catalog.Domain.StoreCopies;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.Application.IntegrationEventHandlers;

/// <summary>
/// Marks <see cref="StoreSummary"/> suspended, unpublishes all published products for that store,
/// and enqueues <see cref="ProductUnpublishedIntegrationEvent"/> records via <see cref="ICatalogOutbox"/>
/// inside the consumer host's single transaction.
/// </summary>
internal sealed class OnVendorSuspendedHandler(
    IStoreSummaryRepository storeSummaryRepository,
    IProductReadRepository productReadRepository,
    IProductRepository productRepository,
    ICatalogOutbox outbox,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<OnVendorSuspendedHandler> logger) : IIntegrationEventHandler<VendorSuspendedIntegrationEvent>
{
    private const int BatchSize = 200;

    public async Task HandleAsync(
        ConsumeContext<VendorSuspendedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        VendorSuspendedIntegrationEvent message = context.Message;
        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.on_vendor_suspended");
        activity?.SetTag("orbit.catalog.event_id", context.EventId);
        activity?.SetTag("orbit.catalog.store_id", message.StoreId);
        activity?.SetTag("orbit.catalog.aggregate_version", context.AggregateVersion);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("VendorSuspended event contained an empty StoreId.");
        }

        long incomingVersion = Math.Max(0, context.AggregateVersion);
        StoreSummaryId storeId = StoreSummaryId.From(message.StoreId);
        StoreSummary? existing = await storeSummaryRepository
            .GetByIdAsync(storeId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null
            && incomingVersion > 0
            && existing.SourceAggregateVersion > 0
            && incomingVersion < existing.SourceAggregateVersion)
        {
            StoreSummaryTelemetry.VendorConsumerEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorSuspended),
                new KeyValuePair<string, object?>("outcome", "ignored_stale"));
            StoreSummaryTelemetry.StaleVendorEventIgnored(
                logger,
                VendorEventTypes.VendorSuspended,
                context.EventId,
                message.StoreId,
                incomingVersion,
                existing.SourceAggregateVersion);
            return;
        }

        if (existing is null)
        {
            StoreDto? store = await vendorsApi
                .GetStoreAsync(message.StoreId, cancellationToken)
                .ConfigureAwait(false);

            string fallbackName = string.IsNullOrWhiteSpace(store?.Name)
                ? $"Store {message.StoreId:D}"
                : store.Name;

            Result<StoreSummary> created = StoreSummary.Create(
                storeId,
                fallbackName,
                store?.NameAr,
                isActive: false,
                incomingVersion,
                timeProvider);
            if (created.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Cannot create suspended StoreSummary for store '{message.StoreId}': {created.Error.Code}.");
            }

            created.Value.ClearDomainEvents();
            await storeSummaryRepository.AddAsync(created.Value, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            Result refreshResult = existing.Refresh(
                existing.Name,
                existing.NameAr,
                isActive: false,
                incomingVersion,
                timeProvider);
            if (refreshResult.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Cannot suspend StoreSummary for store '{message.StoreId}': {refreshResult.Error.Code}.");
            }

            existing.ClearDomainEvents();
        }

        List<Guid> publishedProductIds = await CollectPublishedProductIdsAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        string unpublishReason = BuildUnpublishReason(message.Reason);
        int unpublishedCount = 0;

        foreach (Guid productId in publishedProductIds)
        {
            Product? product = await productRepository
                .GetByIdAsync(ProductId.From(productId), cancellationToken)
                .ConfigureAwait(false);
            if (product is null || product.Status != ProductStatus.Published)
            {
                continue;
            }

            Result unpublishResult = product.Unpublish(unpublishReason, timeProvider);
            if (unpublishResult.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Failed to unpublish product '{productId}' during suspension of store '{message.StoreId}': {unpublishResult.Error.Code}.");
            }

            foreach (ProductUnpublishedDomainEvent domainEvent in product.DomainEvents.OfType<ProductUnpublishedDomainEvent>())
            {
                IReadOnlyList<Guid> variantIds = [.. domainEvent.VariantIds.Select(static id => id.Value)];
                ProductUnpublishedIntegrationEvent integrationEvent = new(
                    domainEvent.EventId,
                    domainEvent.OccurredAt,
                    domainEvent.ProductId.Value,
                    domainEvent.StoreId,
                    domainEvent.Reason,
                    variantIds);

                await outbox.EnqueueAsync(
                    domainEvent.EventId,
                    CatalogEventTypes.ProductUnpublished,
                    domainEvent.Version,
                    domainEvent.OccurredAt,
                    domainEvent.ProductId.Value.ToString("D"),
                    aggregateVersion: domainEvent.OccurredAt.ToUnixTimeMilliseconds(),
                    integrationEvent,
                    cancellationToken).ConfigureAwait(false);
            }

            product.ClearDomainEvents();
            unpublishedCount++;
        }

        activity?.SetTag("orbit.catalog.unpublished_count", unpublishedCount);

        StoreSummaryTelemetry.VendorConsumerEvents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorSuspended),
            new KeyValuePair<string, object?>("outcome", "suspended"));
        StoreSummaryTelemetry.StoreListingsUnpublishedOnSuspension(logger, context.EventId, message.StoreId, unpublishedCount);
        StoreSummaryTelemetry.VendorEventProcessed(logger, VendorEventTypes.VendorSuspended, context.EventId, message.StoreId, "suspended");
    }

    private async Task<List<Guid>> CollectPublishedProductIdsAsync(
        Guid storeId,
        CancellationToken cancellationToken)
    {
        List<Guid> ids = [];
        DateTimeOffset? cursorCreatedAt = null;
        Guid? cursorId = null;

        while (true)
        {
            IReadOnlyList<VendorProductListItem> page = await productReadRepository
                .ListByStoreAsync(
                    storeId,
                    nameof(ProductStatus.Published),
                    BatchSize,
                    cursorCreatedAt,
                    cursorId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (page.Count == 0)
            {
                break;
            }

            foreach (VendorProductListItem item in page)
            {
                ids.Add(item.ProductId);
            }

            if (page.Count < BatchSize)
            {
                break;
            }

            VendorProductListItem last = page[^1];
            cursorCreatedAt = last.CreatedAt;
            cursorId = last.ProductId;
        }

        return ids;
    }

    private static string BuildUnpublishReason(string? vendorReason)
    {
        string raw = string.IsNullOrWhiteSpace(vendorReason)
            ? "Vendor store suspended."
            : $"Vendor suspended: {vendorReason.Trim()}";

        return raw.Length <= Product.MaxReasonLength
            ? raw
            : raw[..Product.MaxReasonLength];
    }
}
