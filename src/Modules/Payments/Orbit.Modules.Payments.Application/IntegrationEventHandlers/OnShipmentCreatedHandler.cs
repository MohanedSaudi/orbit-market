using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.IntegrationEventHandlers;

/// <summary>
/// Handles <see cref="ShipmentCreatedIntegrationEvent"/> inside the consumer host's single EF Core transaction,
/// capturing the sub-order's authorized amount into Escrow (<c>PlatformCash</c> Dr / <c>EscrowLiability</c> Cr)
/// unless the <see cref="PaymentIntent"/> was already pre-captured at checkout (<c>ADR-0017</c>).
/// </summary>
internal sealed class OnShipmentCreatedHandler(
    IOrderingApi orderingApi,
    IPaymentIntentRepository paymentIntentRepository,
    IPaymentProviderGateway providerGateway,
    PaymentLedgerPoster ledgerPoster,
    TimeProvider timeProvider,
    ILogger<OnShipmentCreatedHandler> logger,
    IJournalEntryRepository? journalEntryRepository = null) : IIntegrationEventHandler<ShipmentCreatedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<ShipmentCreatedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ShipmentCreatedIntegrationEvent message = context.Message;
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.on_shipment_created");
        activity?.SetTag("orbit.payments.event_id", context.EventId);
        activity?.SetTag("orbit.payments.shipment_id", message.ShipmentId);
        activity?.SetTag("orbit.payments.sub_order_id", message.SubOrderId);

        if (message.ShipmentId == Guid.Empty || message.SubOrderId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ShipmentCreated event has an empty ShipmentId or SubOrderId.");
        }

        SubOrderSummaryDto? subOrder = await orderingApi
            .GetSubOrderSummaryAsync(message.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            throw new NonRetryableIntegrationEventException($"SubOrder '{message.SubOrderId}' was not found.");
        }

        activity?.SetTag("orbit.payments.order_group_id", subOrder.OrderGroupId);

        if (subOrder.TotalMinorUnits <= 0)
        {
            throw new NonRetryableIntegrationEventException(
                $"SubOrder '{message.SubOrderId}' has non-positive TotalMinorUnits ({subOrder.TotalMinorUnits}).");
        }

        Result<Currency> currencyResult = Currency.FromCode(subOrder.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"SubOrder '{message.SubOrderId}' has invalid currency '{subOrder.CurrencyCode}': {currencyResult.Error.Code}.");
        }

        PaymentIntent? intent = await paymentIntentRepository
            .GetByOrderGroupIdAsync(subOrder.OrderGroupId, cancellationToken)
            .ConfigureAwait(false);
        if (intent is null)
        {
            throw new NonRetryableIntegrationEventException(
                $"PaymentIntent for OrderGroup '{subOrder.OrderGroupId}' was not found.");
        }

        activity?.SetTag("orbit.payments.payment_intent_id", intent.Id.Value);

        if (intent.Amount.Currency != currencyResult.Value)
        {
            throw new NonRetryableIntegrationEventException(
                $"SubOrder currency '{currencyResult.Value.Code}' does not match PaymentIntent currency '{intent.Amount.Currency.Code}'.");
        }

        string ledgerCaptureKey = $"shipment-capture:{message.SubOrderId:N}";
        bool alreadyCapturedForSubOrder = journalEntryRepository is not null
            && await journalEntryRepository
                .GetByIdempotencyKeyAsync($"cap:{ledgerCaptureKey}", cancellationToken)
                .ConfigureAwait(false) is not null;
        bool fullyCaptured = intent.CaptureMode == CaptureMode.CaptureAtCheckout
            ? intent.Status is PaymentStatus.Captured or PaymentStatus.PartiallyRefunded or PaymentStatus.Refunded
            : intent.Status is PaymentStatus.Captured or PaymentStatus.PartiallyRefunded or PaymentStatus.Refunded
                && intent.RemainingCapturableAmount.MinorUnits == 0;

        if (alreadyCapturedForSubOrder || fullyCaptured)
        {
            RecordOutcome("already_captured");
            PaymentsApplicationTelemetry.ShipmentCaptureSkipped(
                logger,
                message.ShipmentId,
                message.SubOrderId,
                intent.Id.Value,
                "already_captured");
            return;
        }

        bool canCapture = intent.Status is PaymentStatus.Authorized or PaymentStatus.PartiallyCaptured
            || (intent.CaptureMode == CaptureMode.AuthThenCapture
                && intent.Status is PaymentStatus.PartiallyRefunded or PaymentStatus.Refunded
                && intent.RemainingCapturableAmount.MinorUnits > 0);
        if (!canCapture)
        {
            throw new NonRetryableIntegrationEventException(
                $"PaymentIntent '{intent.Id.Value}' in status '{intent.Status}' cannot capture on ShipmentCreated.");
        }

        if (subOrder.TotalMinorUnits > intent.RemainingCapturableAmount.MinorUnits)
        {
            throw new NonRetryableIntegrationEventException(
                $"SubOrder '{message.SubOrderId}' amount {subOrder.TotalMinorUnits} exceeds remaining capturable {intent.RemainingCapturableAmount.MinorUnits} on PaymentIntent '{intent.Id.Value}'.");
        }

        if (intent.ProviderReference is null)
        {
            throw new NonRetryableIntegrationEventException(
                $"PaymentIntent '{intent.Id.Value}' has no provider reference to capture.");
        }

        Money captureAmount = Money.FromMinorUnits(subOrder.TotalMinorUnits, currencyResult.Value).Value;
        string idempotencyKey = $"shipment-capture:{message.ShipmentId:N}";

        Result<ProviderOperationResult> providerResult = await providerGateway
            .CapturePaymentAsync(
                new ProviderCapturePaymentRequest(intent.Id, intent.ProviderReference, captureAmount, idempotencyKey),
                cancellationToken)
            .ConfigureAwait(false);
        if (providerResult.IsFailure)
        {
            throw new InvalidOperationException(
                $"Provider capture failed for PaymentIntent '{intent.Id.Value}': {providerResult.Error.Code} ({providerResult.Error.Description}).");
        }

        Result captureResult = intent.Capture(captureAmount, providerResult.Value.ProviderReference, timeProvider);
        if (captureResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Failed to record capture on PaymentIntent '{intent.Id.Value}': {captureResult.Error.Code} ({captureResult.Error.Description}).");
        }

        Result ledgerResult = await ledgerPoster
            .PostCaptureAsync(
                intent,
                captureAmount,
                ledgerCaptureKey,
                $"Capture payment on shipment {message.ShipmentId:D} for sub-order {message.SubOrderId:D}",
                cancellationToken)
            .ConfigureAwait(false);
        if (ledgerResult.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to post capture ledger entry for PaymentIntent '{intent.Id.Value}': {ledgerResult.Error.Code} ({ledgerResult.Error.Description}).");
        }

        RecordOutcome("ok");
        PaymentsApplicationTelemetry.ShipmentCaptureCompleted(
            logger,
            message.ShipmentId,
            message.SubOrderId,
            intent.Id.Value,
            captureAmount.MinorUnits,
            intent.Status);
    }

    private static void RecordOutcome(string outcome) =>
        PaymentsApplicationTelemetry.PaymentOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "shipment_capture"),
            new KeyValuePair<string, object?>("outcome", outcome));
}
