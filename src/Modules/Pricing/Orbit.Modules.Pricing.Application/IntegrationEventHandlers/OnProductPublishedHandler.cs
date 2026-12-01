using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Application.IntegrationEventHandlers;

internal sealed class OnProductPublishedHandler(
    IPriceListRepository priceListRepository,
    PricingPolicyOptions policyOptions,
    TimeProvider timeProvider,
    ILogger<OnProductPublishedHandler> logger) : IIntegrationEventHandler<ProductPublishedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<ProductPublishedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ProductPublishedIntegrationEvent message = context.Message;
        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.on_product_published");
        activity?.SetTag("orbit.pricing.event_id", context.EventId);
        activity?.SetTag("orbit.pricing.product_id", message.ProductId);
        activity?.SetTag("orbit.pricing.store_id", message.StoreId);
        activity?.SetTag("orbit.pricing.variant_count", message.Variants.Count);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ProductPublished event contained an empty StoreId.");
        }

        if (message.Variants.Count == 0)
        {
            PricingTelemetry.CatalogEventsProcessed.Add(
                1,
                new KeyValuePair<string, object?>("event_type", CatalogEventTypes.ProductPublished),
                new KeyValuePair<string, object?>("outcome", "empty_variants"));
            return;
        }

        PriceList? priceList = await priceListRepository
            .GetDefaultByStoreIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        if (priceList is null)
        {
            Result<Money> shippingResult = Money.FromMinorUnits(
                policyOptions.DefaultFlatShippingFeeMinorUnits,
                Currency.Egp);
            if (shippingResult.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Invalid configured DefaultFlatShippingFeeMinorUnits: {shippingResult.Error.Code}.");
            }

            Result<PriceList> createdList = PriceList.CreateDefault(
                message.StoreId,
                shippingResult.Value,
                timeProvider);
            if (createdList.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Cannot create default price list for store '{message.StoreId}': {createdList.Error.Code}.");
            }

            priceList = createdList.Value;
            priceListRepository.Add(priceList);
        }

        decimal taxRate = policyOptions.ResolveTaxRate(message.CategoryId);

        foreach (PublishedVariantItem variant in message.Variants)
        {
            if (variant.VariantId == Guid.Empty)
            {
                throw new NonRetryableIntegrationEventException(
                    $"ProductPublished event '{context.EventId}' contained an empty VariantId.");
            }

            Result<PriceEntry> ensured = priceList.EnsureDefaultEntry(
                SkuId.From(variant.VariantId),
                message.CategoryId,
                variant.Sku,
                taxRate,
                timeProvider);

            if (ensured.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Cannot create default price entry for SKU '{variant.VariantId}': {ensured.Error.Code}.");
            }
        }

        PricingTelemetry.CatalogEventsProcessed.Add(
            1,
            new KeyValuePair<string, object?>("event_type", CatalogEventTypes.ProductPublished),
            new KeyValuePair<string, object?>("outcome", "processed"));
        PricingTelemetry.ProductPublishedProcessed(
            logger,
            context.EventId,
            message.ProductId,
            message.StoreId,
            message.Variants.Count);
    }
}
