using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ordering.Application.IntegrationEventHandlers;

/// <summary>
/// Compensates a pending checkout saga on <see cref="PaymentFailedIntegrationEvent"/> by releasing reserved stock
/// and marking the <see cref="OrderGroup"/> as <see cref="CheckoutStep.Rejected"/>.
/// </summary>
internal sealed class OnPaymentFailedHandler(
    IOrderGroupRepository orderGroupRepository,
    CheckoutSagaCompensation compensation,
    ILogger<OnPaymentFailedHandler> logger) : IIntegrationEventHandler<PaymentFailedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<PaymentFailedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        PaymentFailedIntegrationEvent message = context.Message;
        using Activity? activity = CheckoutTelemetry.ActivitySource.StartActivity("ordering.checkout.on_payment_failed");
        activity?.SetTag("orbit.ordering.order_group_id", message.OrderGroupId);
        activity?.SetTag("orbit.ordering.payment_intent_id", message.PaymentIntentId);

        if (message.OrderGroupId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("PaymentFailed event contained an empty OrderGroupId.");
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

        string reason = string.IsNullOrWhiteSpace(message.Reason) ? "Payment authorization failed." : message.Reason.Trim();
        await compensation
            .CompensateAsync(
                orderGroup,
                reason,
                isExpired: false,
                voidPayment: false,
                alreadyExpiredReservationId: null,
                cancellationToken)
            .ConfigureAwait(false);

        _ = logger;
    }
}
