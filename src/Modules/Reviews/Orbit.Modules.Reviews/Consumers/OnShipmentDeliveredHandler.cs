using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Contracts;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Reviews.Persistence;

namespace Orbit.Modules.Reviews.Consumers;

internal sealed class OnShipmentDeliveredHandler(
    IReviewsRepository repository,
    IOrderingApi orderingApi,
    TimeProvider timeProvider,
    ILogger<OnShipmentDeliveredHandler> logger,
    ICatalogApi? catalogApi = null)
    : IIntegrationEventHandler<ShipmentDeliveredIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<ShipmentDeliveredIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ShipmentDeliveredIntegrationEvent msg = context.Message;

        if (msg.SubOrderId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ShipmentDelivered event contains an empty SubOrderId.");
        }

        using Activity? activity = ReviewsTelemetry.ActivitySource.StartActivity("reviews.consume.shipment_delivered");
        activity?.SetTag("orbit.event_id", context.EventId);
        activity?.SetTag("orbit.ordering.sub_order_id", msg.SubOrderId);

        SubOrderSummaryDto? subOrder = await orderingApi
            .GetSubOrderSummaryAsync(msg.SubOrderId, cancellationToken)
            .ConfigureAwait(false);

        if (subOrder is null)
        {
            return;
        }

        OrderLineDto[] eligibleLines = [.. subOrder.Lines.Where(line => !line.IsCancelled)];
        if (eligibleLines.Length == 0)
        {
            return;
        }

        Dictionary<Guid, Guid> productIdByVariant = [];
        if (catalogApi is not null)
        {
            Guid[] skuIds = [.. eligibleLines.Select(line => line.SkuId).Distinct()];
            IReadOnlyList<VariantSummaryDto> variants = await catalogApi
                .GetVariantsByIdsAsync(skuIds, cancellationToken)
                .ConfigureAwait(false);
            foreach (VariantSummaryDto variant in variants)
            {
                productIdByVariant[variant.VariantId] = variant.ProductId;
            }
        }

        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        List<DeliveredOrderLine> deliveredLines = new(eligibleLines.Length);
        foreach (OrderLineDto line in eligibleLines)
        {
            Guid productId = productIdByVariant.TryGetValue(line.SkuId, out Guid resolvedProductId)
                ? resolvedProductId
                : line.SkuId;

            deliveredLines.Add(DeliveredOrderLine.Create(
                line.OrderLineId,
                subOrder.SubOrderId,
                subOrder.BuyerId,
                productId,
                line.SkuId,
                subOrder.StoreId,
                msg.DeliveredAt,
                nowUtc));
        }

        await repository.UpsertDeliveredOrderLinesAsync(deliveredLines, cancellationToken).ConfigureAwait(false);
        Result saveResult = await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (saveResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(saveResult.Error.Description);
        }

        ReviewsTelemetry.DeliveredLinesRecorded.Add(deliveredLines.Count);
        ReviewsTelemetry.DeliveredLinesMaterialized(logger, deliveredLines.Count, subOrder.SubOrderId);
    }
}
