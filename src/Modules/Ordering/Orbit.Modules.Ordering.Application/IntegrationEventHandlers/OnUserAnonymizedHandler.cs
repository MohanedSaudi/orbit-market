using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Application.IntegrationEventHandlers;

/// <summary>
/// Handles <see cref="UserAnonymizedIntegrationEvent"/> by erasing shipping/recipient PII across
/// all <see cref="OrderGroup"/> and <see cref="SubOrder"/> aggregates owned by the buyer while
/// preserving anonymized order, payment-intent, and shipment identifiers.
/// </summary>
internal sealed class OnUserAnonymizedHandler(
    IOrderGroupRepository orderGroupRepository,
    ISubOrderRepository subOrderRepository,
    TimeProvider timeProvider,
    ILogger<OnUserAnonymizedHandler> logger) : IIntegrationEventHandler<UserAnonymizedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<UserAnonymizedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        UserAnonymizedIntegrationEvent message = context.Message;
        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.on_user_anonymized");
        activity?.SetTag("orbit.ordering.buyer_id", message.UserId);

        if (message.UserId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("UserAnonymized event has an empty UserId.");
        }

        IReadOnlyList<OrderGroup> orderGroups = await orderGroupRepository
            .GetByBuyerIdAsync(message.UserId, cancellationToken)
            .ConfigureAwait(false);
        foreach (OrderGroup orderGroup in orderGroups)
        {
            orderGroup.AnonymizeShippingAddress(timeProvider);
        }

        IReadOnlyList<SubOrder> subOrders = await subOrderRepository
            .GetByBuyerIdAsync(message.UserId, cancellationToken)
            .ConfigureAwait(false);
        foreach (SubOrder subOrder in subOrders)
        {
            subOrder.AnonymizeShippingAddress(timeProvider);
        }

        activity?.SetTag("orbit.ordering.anonymized_order_groups", orderGroups.Count);
        activity?.SetTag("orbit.ordering.anonymized_sub_orders", subOrders.Count);
        OrderTelemetry.UserPiiAnonymizedCounter.Add(1);
        OrderTelemetry.BuyerShippingAddressesAnonymized(logger, message.UserId, orderGroups.Count, subOrders.Count);
    }
}
