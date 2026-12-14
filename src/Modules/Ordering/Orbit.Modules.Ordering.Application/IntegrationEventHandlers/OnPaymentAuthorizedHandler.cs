using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Checkout;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;

namespace Orbit.Modules.Ordering.Application.IntegrationEventHandlers;

/// <summary>
/// Advances a checkout saga on <see cref="PaymentAuthorizedIntegrationEvent"/> by creating per-vendor
/// <see cref="SubOrder"/>s and emitting <c>OrderGroupPlaced</c> via the transactional outbox, or auto-voiding
/// late authorizations (<c>AR-11</c>) when the reservation window has already expired.
/// </summary>
internal sealed class OnPaymentAuthorizedHandler(
    IOrderGroupRepository orderGroupRepository,
    ISubOrderRepository subOrderRepository,
    CheckoutSagaCompensation compensation,
    TimeProvider timeProvider,
    ILogger<OnPaymentAuthorizedHandler> logger) : IIntegrationEventHandler<PaymentAuthorizedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<PaymentAuthorizedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        PaymentAuthorizedIntegrationEvent message = context.Message;
        using Activity? activity = CheckoutTelemetry.ActivitySource.StartActivity("ordering.checkout.on_payment_authorized");
        activity?.SetTag("orbit.ordering.order_group_id", message.OrderGroupId);
        activity?.SetTag("orbit.ordering.payment_intent_id", message.PaymentIntentId);

        if (message.OrderGroupId == Guid.Empty || message.PaymentIntentId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("PaymentAuthorized event has an empty OrderGroupId or PaymentIntentId.");
        }

        OrderGroup? orderGroup = await orderGroupRepository
            .GetByIdAsync(OrderGroupId.From(message.OrderGroupId), cancellationToken)
            .ConfigureAwait(false);
        if (orderGroup is null)
        {
            throw new NonRetryableIntegrationEventException($"OrderGroup '{message.OrderGroupId}' was not found.");
        }

        if (orderGroup.Step == CheckoutStep.Completed)
        {
            return;
        }

        if (orderGroup.Step is CheckoutStep.Expired or CheckoutStep.Rejected)
        {
            await compensation
                .VoidLateAuthorizationAsync(orderGroup.Id.Value, message.PaymentIntentId, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (orderGroup.Step == CheckoutStep.Compensating || orderGroup.IsExpired(timeProvider))
        {
            await compensation
                .CompensateAsync(
                    orderGroup,
                    CheckoutSagaCompensation.LateAuthorizationReason,
                    isExpired: true,
                    voidPayment: true,
                    alreadyExpiredReservationId: null,
                    cancellationToken)
                .ConfigureAwait(false);
            CheckoutTelemetry.LateAuthVoidedCounter.Add(1);
            CheckoutTelemetry.LateAuthorizationVoided(logger, orderGroup.Id.Value, message.PaymentIntentId);
            return;
        }

        if (orderGroup.Step != CheckoutStep.PaymentInitiated)
        {
            throw new NonRetryableIntegrationEventException(
                $"OrderGroup '{orderGroup.Id.Value}' cannot process PaymentAuthorized in step '{orderGroup.Step}'.");
        }

        if (orderGroup.PaymentIntentId.HasValue && orderGroup.PaymentIntentId.Value != message.PaymentIntentId)
        {
            throw new NonRetryableIntegrationEventException(
                $"PaymentAuthorized intent '{message.PaymentIntentId}' does not match OrderGroup intent '{orderGroup.PaymentIntentId.Value}'.");
        }

        CheckoutPricingSnapshot snapshot = orderGroup.PricingSnapshot
            ?? throw new NonRetryableIntegrationEventException(
                $"OrderGroup '{orderGroup.Id.Value}' is missing its frozen PricingSnapshot.");

        List<SubOrder> subOrders = BuildSubOrders(orderGroup, snapshot);
        Result completeResult = orderGroup.Complete([.. subOrders.Select(s => s.Id)], timeProvider);
        if (completeResult.IsFailure)
        {
            if (completeResult.Error == CheckoutErrors.Expired)
            {
                await compensation
                    .CompensateAsync(
                        orderGroup,
                        CheckoutSagaCompensation.LateAuthorizationReason,
                        isExpired: true,
                        voidPayment: true,
                        alreadyExpiredReservationId: null,
                        cancellationToken)
                    .ConfigureAwait(false);
                CheckoutTelemetry.LateAuthVoidedCounter.Add(1);
                CheckoutTelemetry.LateAuthorizationVoided(logger, orderGroup.Id.Value, message.PaymentIntentId);
                return;
            }

            throw new NonRetryableIntegrationEventException(
                $"Failed to complete OrderGroup '{orderGroup.Id.Value}': {completeResult.Error.Code} ({completeResult.Error.Description}).");
        }

        await subOrderRepository.AddRangeAsync(subOrders, cancellationToken).ConfigureAwait(false);

        CheckoutTelemetry.CheckoutCompletedCounter.Add(
            1,
            new KeyValuePair<string, object?>("vendor_count", subOrders.Count));
        CheckoutTelemetry.CheckoutCompleted(logger, orderGroup.Id.Value, subOrders.Count);
    }

    private List<SubOrder> BuildSubOrders(OrderGroup orderGroup, CheckoutPricingSnapshot snapshot)
    {
        List<SubOrder> subOrders = [];
        foreach (IGrouping<Guid, CheckoutSnapshotLine> vendorGroup in snapshot.Lines.GroupBy(line => line.StoreId))
        {
            Currency currency = Currency.FromCode(snapshot.CurrencyCode).Value;
            Money shippingFee = Money.FromMinorUnits(snapshot.GetShippingFeeMinorUnits(vendorGroup.Key), currency).Value;

            List<OrderLineInput> lineInputs = [];
            foreach (CheckoutSnapshotLine line in vendorGroup)
            {
                Result<PriceSnapshot> priceSnapshot = PriceSnapshot.CreateFromAmounts(
                    Money.FromMinorUnits(line.UnitPriceMinorUnits, currency).Value,
                    Money.FromMinorUnits(line.GrossAmountMinorUnits, currency).Value,
                    Money.FromMinorUnits(line.DiscountAmountMinorUnits, currency).Value,
                    Money.FromMinorUnits(line.NetAmountMinorUnits, currency).Value,
                    line.TaxRate,
                    Money.FromMinorUnits(line.TaxAmountMinorUnits, currency).Value,
                    line.CommissionRate,
                    snapshot.PricedAt,
                    line.MinItemCommissionFeeMinorUnits);
                if (priceSnapshot.IsFailure)
                {
                    throw new NonRetryableIntegrationEventException(
                        $"Invalid frozen PriceSnapshot for SKU '{line.SkuId}': {priceSnapshot.Error.Description}");
                }

                lineInputs.Add(new OrderLineInput(
                    line.StoreId,
                    line.SkuId,
                    line.SkuCode,
                    Quantity.CreatePositive(line.Quantity).Value,
                    priceSnapshot.Value));
            }

            Result<SubOrder> placed = SubOrder.Place(
                orderGroup.Id,
                orderGroup.BuyerId,
                vendorGroup.Key,
                orderGroup.ShippingAddress,
                shippingFee,
                lineInputs,
                timeProvider);
            if (placed.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Failed to place SubOrder for store '{vendorGroup.Key}': {placed.Error.Code} ({placed.Error.Description}).");
            }

            subOrders.Add(placed.Value);
        }

        return subOrders;
    }
}
