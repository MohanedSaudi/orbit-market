using System.Globalization;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Notifications.Rendering;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;

namespace Orbit.Modules.Notifications.Consumers;

internal sealed class OnOrderGroupPlacedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<OrderGroupPlacedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        OrderGroupPlacedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.BuyerId,
            knownEmail: null,
            TemplateKeys.OrderGroupPlaced,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["orderGroupId"] = msg.OrderGroupId.ToString("D"),
                ["total"] = NotificationConsumerDispatcher.FormatMinorUnits(msg.GrandTotalMinorUnits),
                ["currency"] = msg.CurrencyCode,
                ["subOrderCount"] = msg.SubOrderIds.Count.ToString(CultureInfo.InvariantCulture),
            },
            cancellationToken);
    }
}

internal sealed class OnOrderConfirmedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<OrderConfirmedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<OrderConfirmedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        OrderConfirmedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.BuyerId,
            knownEmail: null,
            TemplateKeys.OrderConfirmed,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["subOrderId"] = msg.SubOrderId.ToString("D"),
            },
            cancellationToken);
    }
}

internal sealed class OnOrderShippedHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<OrderShippedIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<OrderShippedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        OrderShippedIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.BuyerId,
            knownEmail: null,
            TemplateKeys.OrderShipped,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["subOrderId"] = msg.SubOrderId.ToString("D"),
                ["shipmentId"] = msg.ShipmentId.ToString("D"),
            },
            cancellationToken);
    }
}

internal sealed class OnOrderCancelledHandler(NotificationConsumerDispatcher dispatcher)
    : IIntegrationEventHandler<OrderCancelledIntegrationEvent>
{
    public Task HandleAsync(ConsumeContext<OrderCancelledIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        OrderCancelledIntegrationEvent msg = context.Message;
        return dispatcher.DispatchToUserAsync(
            context.EventId,
            context.EventType,
            msg.BuyerId,
            knownEmail: null,
            TemplateKeys.OrderCancelled,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["subOrderId"] = msg.SubOrderId.ToString("D"),
                ["reason"] = msg.Reason,
                ["refundable"] = NotificationConsumerDispatcher.FormatMinorUnits(msg.RefundableMinorUnits),
                ["currency"] = msg.CurrencyCode,
            },
            cancellationToken);
    }
}
