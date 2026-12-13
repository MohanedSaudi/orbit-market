using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Ledger.ReverseEntry;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.IntegrationEventHandlers;

/// <summary>
/// Sole return-refund trigger in Payments (resolves AR-01; never refund on <c>ReturnReceived</c>).
/// Issues the exact allocated refund amount via the payment gateway, records <c>RefundIssued</c>,
/// and posts strictly append-only balanced ledger entries: proportional commission reversal plus vendor
/// debit (creating a negative receivable balance when needed) if already settled, or an escrow refund
/// if funds are still held in escrow.
/// </summary>
internal sealed class OnReturnCompletedHandler(
    IOrderingApi orderingApi,
    IPaymentIntentRepository paymentIntentRepository,
    IJournalEntryRepository journalEntryRepository,
    IPaymentProviderGateway providerGateway,
    PaymentLedgerPoster ledgerPoster,
    IRequestHandler<PostReturnReversalCommand, Result<Guid>> postReturnReversalHandler,
    TimeProvider timeProvider,
    ILogger<OnReturnCompletedHandler> logger) : IIntegrationEventHandler<ReturnCompletedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<ReturnCompletedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ReturnCompletedIntegrationEvent message = context.Message;
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.on_return_completed");
        activity?.SetTag("orbit.payments.event_id", context.EventId);
        activity?.SetTag("orbit.payments.return_request_id", message.ReturnRequestId);
        activity?.SetTag("orbit.payments.sub_order_id", message.SubOrderId);
        activity?.SetTag("orbit.payments.order_group_id", message.OrderGroupId);
        activity?.SetTag("orbit.payments.store_id", message.StoreId);

        if (message.ReturnRequestId == Guid.Empty
            || message.SubOrderId == Guid.Empty
            || message.OrderGroupId == Guid.Empty
            || message.BuyerId == Guid.Empty
            || message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("ReturnCompleted event has an empty required identifier.");
        }

        if (message.RefundMinorUnits < 0)
        {
            throw new NonRetryableIntegrationEventException("ReturnCompleted event has a negative RefundMinorUnits.");
        }

        Result<Currency> currencyResult = Currency.FromCode(message.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"ReturnCompleted event has invalid currency '{message.CurrencyCode}': {currencyResult.Error.Code}.");
        }

        if (message.RefundMinorUnits == 0)
        {
            RecordOutcome("return_refund", "zero_amount");
            return;
        }

        string refundKey = $"return-refund:{message.ReturnRequestId:N}";
        string reversalKey = $"return-reversal:{message.ReturnRequestId:N}";
        string escrowRefundKey = $"ref:{refundKey}";

        if (await journalEntryRepository.GetByIdempotencyKeyAsync(reversalKey, cancellationToken).ConfigureAwait(false) is not null
            || await journalEntryRepository.GetByIdempotencyKeyAsync(escrowRefundKey, cancellationToken).ConfigureAwait(false) is not null)
        {
            RecordOutcome("return_refund", "already_processed");
            return;
        }

        Currency currency = currencyResult.Value;

        SubOrderSummaryDto? subOrder = await orderingApi
            .GetSubOrderSummaryAsync(message.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            throw new NonRetryableIntegrationEventException($"SubOrder '{message.SubOrderId}' was not found.");
        }

        if (subOrder.OrderGroupId != message.OrderGroupId
            || subOrder.StoreId != message.StoreId
            || subOrder.BuyerId != message.BuyerId
            || !string.Equals(subOrder.CurrencyCode, currency.Code, StringComparison.OrdinalIgnoreCase)
            || message.RefundMinorUnits > subOrder.TotalMinorUnits)
        {
            throw new NonRetryableIntegrationEventException(
                $"ReturnCompleted payload for ReturnRequest '{message.ReturnRequestId}' does not match authoritative SubOrder '{message.SubOrderId}'.");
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

        if (intent.Amount.Currency != currency)
        {
            throw new NonRetryableIntegrationEventException(
                $"ReturnCompleted currency '{currency.Code}' does not match PaymentIntent currency '{intent.Amount.Currency.Code}'.");
        }

        if (intent.Status is PaymentStatus.Voided or PaymentStatus.Failed)
        {
            throw new NonRetryableIntegrationEventException(
                $"PaymentIntent '{intent.Id.Value}' in terminal non-refundable status '{intent.Status}' cannot refund return '{message.ReturnRequestId}'.");
        }

        if (intent.Status is PaymentStatus.Pending or PaymentStatus.Authorized)
        {
            throw new InvalidOperationException(
                $"PaymentIntent '{intent.Id.Value}' is not yet captured for ReturnRequest '{message.ReturnRequestId}'.");
        }

        if (message.RefundMinorUnits > intent.RemainingRefundableAmount.MinorUnits)
        {
            throw new NonRetryableIntegrationEventException(
                $"ReturnCompleted refund {message.RefundMinorUnits} exceeds remaining refundable {intent.RemainingRefundableAmount.MinorUnits} for PaymentIntent '{intent.Id.Value}'.");
        }

        if (intent.ProviderReference is null)
        {
            throw new NonRetryableIntegrationEventException(
                $"PaymentIntent '{intent.Id.Value}' has no provider reference to refund.");
        }

        JournalEntry? commissionEntry = await journalEntryRepository
            .GetByIdempotencyKeyAsync($"commission:{message.SubOrderId:N}", cancellationToken)
            .ConfigureAwait(false);
        JournalEntry? escrowReleaseEntry = await journalEntryRepository
            .GetByIdempotencyKeyAsync($"escrow-release:{message.SubOrderId:N}", cancellationToken)
            .ConfigureAwait(false);
        bool isSettled = commissionEntry is not null || escrowReleaseEntry is not null;

        ReturnCommissionReversalBreakdown? breakdown = null;
        if (isSettled)
        {
            long settledCommission = commissionEntry?.TotalDebits.MinorUnits ?? 0L;
            Result<ReturnCommissionReversalBreakdown> breakdownResult = ReturnCommissionReversalCalculator.Calculate(
                subOrder,
                currency,
                message.RefundMinorUnits,
                settledCommission);
            if (breakdownResult.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Failed to calculate return commission reversal for ReturnRequest '{message.ReturnRequestId}': {breakdownResult.Error.Code} ({breakdownResult.Error.Description}).");
            }

            breakdown = breakdownResult.Value;
        }

        Money refundAmount = Money.FromMinorUnits(message.RefundMinorUnits, currency).Value;
        string reason = BuildReason(message.ReturnRequestId, message.SubOrderId, message.Reason);

        Result<ProviderOperationResult> providerResult = await providerGateway
            .RefundPaymentAsync(
                new ProviderRefundPaymentRequest(intent.Id, intent.ProviderReference, refundAmount, reason, refundKey),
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
                $"Failed to record return refund on PaymentIntent '{intent.Id.Value}': {refundResult.Error.Code} ({refundResult.Error.Description}).");
        }

        if (isSettled)
        {
            Result<Guid> reversalResult = await postReturnReversalHandler
                .HandleAsync(
                    new PostReturnReversalCommand(
                        message.ReturnRequestId,
                        message.SubOrderId,
                        message.StoreId,
                        breakdown!.RefundAmount.MinorUnits,
                        breakdown.CommissionReversal.MinorUnits,
                        currency.Code,
                        reversalKey,
                        reason),
                    cancellationToken)
                .ConfigureAwait(false);
            if (reversalResult.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Failed to post return reversal for ReturnRequest '{message.ReturnRequestId}': {reversalResult.Error.Code} ({reversalResult.Error.Description}).");
            }

            RecordOutcome("return_refund", "settled_reversed");
            PaymentsApplicationTelemetry.ReturnCompletedProcessed(
                logger,
                message.ReturnRequestId,
                message.SubOrderId,
                intent.Id.Value,
                "settled_reversal",
                breakdown.RefundAmount.MinorUnits,
                breakdown.CommissionReversal.MinorUnits,
                breakdown.VendorDebit.MinorUnits,
                currency.Code);
            return;
        }

        Result escrowRefundResult = await ledgerPoster
            .PostRefundAsync(intent, refundAmount, refundKey, reason, cancellationToken)
            .ConfigureAwait(false);
        if (escrowRefundResult.IsFailure)
        {
            throw new InvalidOperationException(
                $"Failed to post escrow refund ledger entry for ReturnRequest '{message.ReturnRequestId}': {escrowRefundResult.Error.Code} ({escrowRefundResult.Error.Description}).");
        }

        RecordOutcome("return_refund", "escrow_refunded");
        PaymentsApplicationTelemetry.ReturnCompletedProcessed(
            logger,
            message.ReturnRequestId,
            message.SubOrderId,
            intent.Id.Value,
            "escrow_refund",
            refundAmount.MinorUnits,
            0L,
            0L,
            currency.Code);
    }

    private static string BuildReason(Guid returnRequestId, Guid subOrderId, string? reason)
    {
        string trimmed = string.IsNullOrWhiteSpace(reason) ? "Return completed" : reason.Trim();
        string formatted = $"ReturnCompleted:{subOrderId:D}:{returnRequestId:D}: {trimmed}";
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
