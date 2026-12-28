using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;

namespace Orbit.Modules.Fulfillment.Application.IntegrationEventHandlers;

internal sealed partial class OnUserAnonymizedHandler(
    IPendingShipmentRepository pendingShipmentRepository,
    IShipmentRepository shipmentRepository,
    ILogger<OnUserAnonymizedHandler> logger) : IIntegrationEventHandler<UserAnonymizedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<UserAnonymizedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        UserAnonymizedIntegrationEvent message = context.Message;
        using Activity? activity = FulfillmentApplicationTelemetry.ActivitySource.StartActivity("fulfillment.on_user_anonymized");
        activity?.SetTag("orbit.fulfillment.buyer_id", message.UserId);

        if (message.UserId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("UserAnonymized event has an empty UserId.");
        }

        IReadOnlyList<PendingShipment> pendingShipments = await pendingShipmentRepository
            .GetByBuyerIdAsync(message.UserId, cancellationToken)
            .ConfigureAwait(false);

        int anonymizedCount = 0;
        foreach (PendingShipment pending in pendingShipments)
        {
            if (pending.BookedShipmentId is not { } shipmentId)
            {
                continue;
            }

            Shipment? shipment = await shipmentRepository
                .GetByIdAsync(shipmentId, cancellationToken)
                .ConfigureAwait(false);
            if (shipment is not null && IsTerminal(shipment.Status))
            {
                pending.AnonymizeShippingAddress();
                anonymizedCount++;
            }
        }

        activity?.SetTag("orbit.fulfillment.anonymized_shipments", anonymizedCount);
        LogRecipientPiiScrubbed(logger, message.UserId, anonymizedCount);
    }

    private static bool IsTerminal(ShipmentStatus status) =>
        status is ShipmentStatus.Delivered or ShipmentStatus.DeliveryFailed or ShipmentStatus.ReturnReceived;

    [LoggerMessage(EventId = 6301, Level = LogLevel.Information,
        Message = "Scrubbed recipient PII on {AnonymizedCount} terminal shipment record(s) for buyer {BuyerId}.")]
    private static partial void LogRecipientPiiScrubbed(ILogger logger, Guid buyerId, int anonymizedCount);
}
