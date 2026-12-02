using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Application.IntegrationEventHandlers;

/// <summary>
/// Compensates a pending checkout saga on <see cref="ReservationExpiredIntegrationEvent"/> by voiding any
/// pending payment authorization and marking the <see cref="OrderGroup"/> as <see cref="CheckoutStep.Expired"/>.
/// </summary>
internal sealed class OnReservationExpiredHandler(
    IOrderGroupRepository orderGroupRepository,
    CheckoutSagaCompensation compensation,
    ILogger<OnReservationExpiredHandler> logger) : IIntegrationEventHandler<ReservationExpiredIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<ReservationExpiredIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ReservationExpiredIntegrationEvent message = context.Message;
        using Activity? activity = CheckoutTelemetry.ActivitySource.StartActivity("ordering.checkout.on_reservation_expired");
        activity?.SetTag("orbit.ordering.order_group_id", message.OrderGroupId);
        activity?.SetTag("orbit.ordering.reservation_id", message.ReservationId);

        if (message.OrderGroupId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ReservationExpired event contained an empty OrderGroupId.");
        }

        OrderGroup? orderGroup = await orderGroupRepository
            .GetByIdAsync(OrderGroupId.From(message.OrderGroupId), cancellationToken)
            .ConfigureAwait(false);
        if (orderGroup is null)
        {
            throw new NonRetryableIntegrationEventException($"OrderGroup '{message.OrderGroupId}' was not found.");
        }

        if (orderGroup.Step is CheckoutStep.Completed or CheckoutStep.Rejected or CheckoutStep.Expired)
        {
            return;
        }

        await compensation
            .CompensateAsync(
                orderGroup,
                "Stock reservation expired.",
                isExpired: true,
                voidPayment: true,
                alreadyExpiredReservationId: message.ReservationId == Guid.Empty ? null : message.ReservationId,
                cancellationToken)
            .ConfigureAwait(false);

        _ = logger;
    }
}
