using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.IntegrationEventHandlers;

/// <summary>
/// Handles <see cref="LineCancelledIntegrationEvent"/> inside the consumer host's single EF Core transaction
/// (<c>ADR-0019</c>), executing either a partial escrow refund with double-entry ledger reversal, a full void when
/// the sole uncaptured line matches the authorization amount, or a deferred auth hold so sibling lines capture cleanly.
/// </summary>
internal sealed class OnLineCancelledHandler(
    IPaymentIntentRepository paymentIntentRepository,
    IPaymentProviderGateway providerGateway,
    PaymentLedgerPoster ledgerPoster,
    TimeProvider timeProvider,
    ILogger<OnLineCancelledHandler> logger) : IIntegrationEventHandler<LineCancelledIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<LineCancelledIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        LineCancelledIntegrationEvent message = context.Message;
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.on_line_cancelled");
        activity?.SetTag("orbit.payments.event_id", context.EventId);
        activity?.SetTag("orbit.payments.order_group_id", message.OrderGroupId);
        activity?.SetTag("orbit.payments.sub_order_id", message.SubOrderId);
        activity?.SetTag("orbit.payments.order_line_id", message.OrderLineId);

        if (message.OrderGroupId == Guid.Empty || message.SubOrderId == Guid.Empty || message.OrderLineId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                "LineCancelled event has an empty OrderGroupId, SubOrderId, or OrderLineId.");
        }

        if (message.LineNetMinorUnits < 0)
        {
            throw new NonRetryableIntegrationEventException("LineCancelled event has a negative LineNetMinorUnits.");
        }

        Result<Currency> currencyResult = Currency.FromCode(message.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"LineCancelled event has invalid currency '{message.CurrencyCode}': {currencyResult.Error.Code}.");
        }

        if (message.LineNetMinorUnits == 0)
        {
            RecordOutcome("line_cancel_noop", "zero_amount");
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
                $"LineCancelled currency '{currencyResult.Value.Code}' does not match PaymentIntent currency '{intent.Amount.Currency.Code}'.");
        }

        if (intent.Status is PaymentStatus.Voided or PaymentStatus.Failed or PaymentStatus.Refunded)
        {
            RecordOutcome("line_cancel_noop", "already_terminal");
            PaymentsApplicationTelemetry.LineCancelledProcessed(
                logger,
                message.SubOrderId,
                message.OrderLineId,
                intent.Id.Value,
                "noop",
                intent.Status);
            return;
        }

        string reason = BuildReason(message.SubOrderId, message.OrderLineId, message.Reason);

        // Pre-ship line cancellations on AuthThenCapture have not been captured yet even if a sibling SubOrder
        // already shipped (PartiallyCaptured). Only refund when funds were actually captured for this order.
        bool isUncapturedLine = intent.CapturedAmount.MinorUnits == 0 ||
            (intent.CaptureMode == CaptureMode.AuthThenCapture &&
             intent.Status is PaymentStatus.Authorized or PaymentStatus.PartiallyCaptured);

        if (isUncapturedLine)
        {
            await HandleUncapturedVoidAsync(intent, message, reason, cancellationToken).ConfigureAwait(false);
            return;
        }

        await HandleCapturedRefundAsync(intent, message, currencyResult.Value, reason, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task HandleUncapturedVoidAsync(
        PaymentIntent intent,
        LineCancelledIntegrationEvent message,
        string reason,
        CancellationToken cancellationToken)
    {
        if (intent.CapturedAmount.MinorUnits > 0 || message.LineNetMinorUnits < intent.Amount.MinorUnits)
        {
            RecordOutcome("line_cancel_void", "partial_auth_deferred");
            PaymentsApplicationTelemetry.LineCancelledDeferred(
                logger,
                message.SubOrderId,
                message.OrderLineId,
                intent.Id.Value,
                message.LineNetMinorUnits,
                intent.Amount.MinorUnits);
            return;
        }

        string idempotencyKey = $"line-cancel-void:{message.OrderLineId:N}";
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

        RecordOutcome("line_cancel_void", "ok");
        PaymentsApplicationTelemetry.LineCancelledProcessed(
            logger,
            message.SubOrderId,
            message.OrderLineId,
            intent.Id.Value,
            "void",
            intent.Status);
    }

    private async Task HandleCapturedRefundAsync(
        PaymentIntent intent,
        LineCancelledIntegrationEvent message,
        Currency currency,
        string reason,
        CancellationToken cancellationToken)
    {
        if (intent.RemainingRefundableAmount.MinorUnits == 0)
        {
            RecordOutcome("line_cancel_noop", "already_fully_refunded");
            return;
        }

        if (message.LineNetMinorUnits > intent.RemainingRefundableAmount.MinorUnits)
        {
            throw new NonRetryableIntegrationEventException(
                $"LineCancelled amount {message.LineNetMinorUnits} exceeds remaining refundable {intent.RemainingRefundableAmount.MinorUnits} for PaymentIntent '{intent.Id.Value}'.");
        }

        if (intent.ProviderReference is null)
        {
            throw new NonRetryableIntegrationEventException(
                $"PaymentIntent '{intent.Id.Value}' has no provider reference to refund.");
        }

        Money refundAmount = Money.FromMinorUnits(message.LineNetMinorUnits, currency).Value;
        string idempotencyKey = $"line-cancel-refund:{message.OrderLineId:N}";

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

        RecordOutcome("line_cancel_refund", "ok");
        PaymentsApplicationTelemetry.LineCancelledProcessed(
            logger,
            message.SubOrderId,
            message.OrderLineId,
            intent.Id.Value,
            "refund",
            intent.Status);
    }

    private static string BuildReason(Guid subOrderId, Guid orderLineId, string? reason)
    {
        string trimmed = string.IsNullOrWhiteSpace(reason) ? "Order line cancelled" : reason.Trim();
        string formatted = $"LineCancelled:{subOrderId:D}:{orderLineId:D}: {trimmed}";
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
