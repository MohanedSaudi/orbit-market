using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.IntegrationEventHandlers;

/// <summary>
/// Handles <see cref="OrderCancelledIntegrationEvent"/> inside the consumer host's single EF Core transaction
/// (<c>ADR-0019</c>), executing either an authorization void or a captured-escrow refund with double-entry ledger
/// reversal per <c>ADR-0017</c>.
/// </summary>
internal sealed class OnOrderCancelledHandler(
    IPaymentIntentRepository paymentIntentRepository,
    IPaymentProviderGateway providerGateway,
    PaymentLedgerPoster ledgerPoster,
    TimeProvider timeProvider,
    ILogger<OnOrderCancelledHandler> logger,
    IJournalEntryRepository? journalEntryRepository = null) : IIntegrationEventHandler<OrderCancelledIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<OrderCancelledIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        OrderCancelledIntegrationEvent message = context.Message;
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.on_order_cancelled");
        activity?.SetTag("orbit.payments.event_id", context.EventId);
        activity?.SetTag("orbit.payments.order_group_id", message.OrderGroupId);
        activity?.SetTag("orbit.payments.sub_order_id", message.SubOrderId);

        if (message.OrderGroupId == Guid.Empty || message.SubOrderId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("OrderCancelled event has an empty OrderGroupId or SubOrderId.");
        }

        if (message.RefundableMinorUnits < 0)
        {
            throw new NonRetryableIntegrationEventException("OrderCancelled event has a negative RefundableMinorUnits.");
        }

        Result<Currency> currencyResult = Currency.FromCode(message.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"OrderCancelled event has invalid currency '{message.CurrencyCode}': {currencyResult.Error.Code}.");
        }

        if (message.RefundableMinorUnits == 0)
        {
            RecordOutcome("cancel_noop", "zero_amount");
            return;
        }

        PaymentIntent? intent = await paymentIntentRepository
            .GetByOrderGroupIdAsync(message.OrderGroupId, cancellationToken)
            .ConfigureAwait(false);
        if (intent is null)
        {
            throw new NonRetryableIntegrationEventException(
                $"PaymentIntent for OrderGroup '{message.OrderGroupId}' was not found.");
        }

        activity?.SetTag("orbit.payments.payment_intent_id", intent.Id.Value);

        if (intent.Amount.Currency != currencyResult.Value)
        {
            throw new NonRetryableIntegrationEventException(
                $"OrderCancelled currency '{currencyResult.Value.Code}' does not match PaymentIntent currency '{intent.Amount.Currency.Code}'.");
        }

        if (intent.Status is PaymentStatus.Voided or PaymentStatus.Failed or PaymentStatus.Refunded)
        {
            RecordOutcome("cancel_noop", "already_terminal");
            PaymentsApplicationTelemetry.OrderCancelledProcessed(
                logger,
                message.SubOrderId,
                intent.Id.Value,
                "noop",
                intent.Status);
            return;
        }

        if (journalEntryRepository is not null
            && await journalEntryRepository
                .GetByIdempotencyKeyAsync($"ref:order-cancel-refund:{message.SubOrderId:N}", cancellationToken)
                .ConfigureAwait(false) is not null)
        {
            RecordOutcome("cancel_noop", "already_refunded");
            return;
        }

        string reason = BuildReason(message.SubOrderId, message.Reason);

        bool isUncapturedSubOrder = intent.CapturedAmount.MinorUnits == 0;
        if (!isUncapturedSubOrder
            && intent.CaptureMode == CaptureMode.AuthThenCapture
            && intent.RemainingCapturableAmount.MinorUnits > 0)
        {
            isUncapturedSubOrder = journalEntryRepository is null
                || await journalEntryRepository
                    .GetByIdempotencyKeyAsync($"cap:shipment-capture:{message.SubOrderId:N}", cancellationToken)
                    .ConfigureAwait(false) is null;
        }

        if (isUncapturedSubOrder)
        {
            await HandleUncapturedVoidAsync(intent, message, reason, cancellationToken).ConfigureAwait(false);
            return;
        }

        await HandleCapturedRefundAsync(intent, message, currencyResult.Value, reason, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task HandleUncapturedVoidAsync(
        PaymentIntent intent,
        OrderCancelledIntegrationEvent message,
        string reason,
        CancellationToken cancellationToken)
    {
        if (intent.CapturedAmount.MinorUnits > 0 || message.RefundableMinorUnits < intent.Amount.MinorUnits)
        {
            // Multi-vendor AuthThenCapture partial cancel: preserve authorization for sibling SubOrders' partial capture.
            RecordOutcome("cancel_void", "partial_auth_deferred");
            PaymentsApplicationTelemetry.OrderCancelledDeferred(
                logger,
                message.SubOrderId,
                intent.Id.Value,
                message.RefundableMinorUnits,
                intent.Amount.MinorUnits);
            return;
        }

        string idempotencyKey = $"order-cancel-void:{message.SubOrderId:N}";
        if (intent.ProviderReference is not null)
        {
            Result<ProviderOperationResult> providerResult = await providerGateway
                .VoidAuthorizationAsync(
                    new ProviderVoidPaymentRequest(intent.Id, intent.ProviderReference, reason, idempotencyKey),
                    cancellationToken)
                .ConfigureAwait(false);
            if (providerResult.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Provider void failed for PaymentIntent '{intent.Id.Value}': {providerResult.Error.Code} ({providerResult.Error.Description}).");
            }
        }

        Result voidResult = intent.Void(reason, timeProvider);
        if (voidResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Failed to void PaymentIntent '{intent.Id.Value}': {voidResult.Error.Code} ({voidResult.Error.Description}).");
        }

        RecordOutcome("cancel_void", "ok");
        PaymentsApplicationTelemetry.OrderCancelledProcessed(
            logger,
            message.SubOrderId,
            intent.Id.Value,
            "void",
            intent.Status);
    }

    private async Task HandleCapturedRefundAsync(
        PaymentIntent intent,
        OrderCancelledIntegrationEvent message,
        Currency currency,
        string reason,
        CancellationToken cancellationToken)
    {
        if (intent.RemainingRefundableAmount.MinorUnits == 0)
        {
            RecordOutcome("cancel_noop", "already_fully_refunded");
            return;
        }

        if (message.RefundableMinorUnits > intent.RemainingRefundableAmount.MinorUnits)
        {
            throw new NonRetryableIntegrationEventException(
                $"OrderCancelled refundable amount {message.RefundableMinorUnits} exceeds remaining refundable {intent.RemainingRefundableAmount.MinorUnits} for PaymentIntent '{intent.Id.Value}'.");
        }

        if (intent.ProviderReference is null)
        {
            throw new NonRetryableIntegrationEventException(
                $"PaymentIntent '{intent.Id.Value}' has no provider reference to refund.");
        }

        Money refundAmount = Money.FromMinorUnits(message.RefundableMinorUnits, currency).Value;
        string idempotencyKey = $"order-cancel-refund:{message.SubOrderId:N}";

        Result<ProviderOperationResult> providerResult = await providerGateway
            .RefundPaymentAsync(
                new ProviderRefundPaymentRequest(intent.Id, intent.ProviderReference, refundAmount, reason, idempotencyKey),
                cancellationToken)
            .ConfigureAwait(false);
        if (providerResult.IsFailure)
        {
            throw new InvalidOperationException(
                $"Provider refund failed for PaymentIntent '{intent.Id.Value}': {providerResult.Error.Code} ({providerResult.Error.Description}).");
        }

        Result refundResult = intent.Refund(refundAmount, reason, providerResult.Value.ProviderReference, timeProvider);
        if (refundResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Failed to record refund on PaymentIntent '{intent.Id.Value}': {refundResult.Error.Code} ({refundResult.Error.Description}).");
        }

        Result ledgerResult = await ledgerPoster
            .PostRefundAsync(intent, refundAmount, idempotencyKey, reason, cancellationToken)
            .ConfigureAwait(false);
        if (ledgerResult.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to post refund ledger entry for PaymentIntent '{intent.Id.Value}': {ledgerResult.Error.Code} ({ledgerResult.Error.Description}).");
        }

        RecordOutcome("cancel_refund", "ok");
        PaymentsApplicationTelemetry.OrderCancelledProcessed(
            logger,
            message.SubOrderId,
            intent.Id.Value,
            "refund",
            intent.Status);
    }

    private static string BuildReason(Guid subOrderId, string? reason)
    {
        string trimmed = string.IsNullOrWhiteSpace(reason) ? "Order cancelled" : reason.Trim();
        string formatted = $"OrderCancelled:{subOrderId:D}: {trimmed}";
        return formatted.Length <= PaymentIntent.MaxReasonLength
            ? formatted
            : formatted[..PaymentIntent.MaxReasonLength];
    }

    private static void RecordOutcome(string operation, string outcome) =>
        PaymentsApplicationTelemetry.PaymentOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("outcome", outcome));
}
