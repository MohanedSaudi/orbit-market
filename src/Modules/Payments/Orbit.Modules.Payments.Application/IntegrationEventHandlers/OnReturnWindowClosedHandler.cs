using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Ledger.ChargeCommission;
using Orbit.Modules.Payments.Application.Ledger.ReleaseEscrow;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.IntegrationEventHandlers;

/// <summary>
/// Handles <see cref="ReturnWindowClosedIntegrationEvent"/> inside the consumer host's single EF Core transaction,
/// posting balanced double-entry ledger entries for R1 single-rate commission (<c>Escrow -&gt; CommissionRevenue</c>)
/// on net goods excluding shipping and escrow release (<c>Escrow -&gt; VendorPayable</c>), staging
/// <c>CommissionCharged</c>, <c>EscrowReleased</c>, and <c>VendorBalanceCredited</c> via the transactional outbox.
/// </summary>
internal sealed class OnReturnWindowClosedHandler(
    IOrderingApi orderingApi,
    IPaymentIntentRepository paymentIntentRepository,
    IRequestHandler<ChargeCommissionCommand, Result<Guid>> chargeCommissionHandler,
    IRequestHandler<ReleaseEscrowCommand, Result<Guid>> releaseEscrowHandler,
    ILogger<OnReturnWindowClosedHandler> logger,
    IJournalEntryRepository? journalEntryRepository = null) : IIntegrationEventHandler<ReturnWindowClosedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<ReturnWindowClosedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ReturnWindowClosedIntegrationEvent message = context.Message;
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.on_return_window_closed");
        activity?.SetTag("orbit.payments.event_id", context.EventId);
        activity?.SetTag("orbit.payments.sub_order_id", message.SubOrderId);
        activity?.SetTag("orbit.payments.order_group_id", message.OrderGroupId);
        activity?.SetTag("orbit.payments.store_id", message.StoreId);

        if (message.SubOrderId == Guid.Empty
            || message.OrderGroupId == Guid.Empty
            || message.StoreId == Guid.Empty
            || message.TotalMinorUnits <= 0)
        {
            throw new NonRetryableIntegrationEventException("ReturnWindowClosed event has invalid identifiers or non-positive total.");
        }

        Result<Currency> currencyResult = Currency.FromCode(message.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"ReturnWindowClosed event has invalid currency '{message.CurrencyCode}': {currencyResult.Error.Code}.");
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
            || !string.Equals(subOrder.CurrencyCode, currency.Code, StringComparison.OrdinalIgnoreCase)
            || subOrder.TotalMinorUnits != message.TotalMinorUnits)
        {
            throw new NonRetryableIntegrationEventException(
                $"ReturnWindowClosed payload for SubOrder '{message.SubOrderId}' does not match authoritative Ordering summary.");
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
                $"SubOrder currency '{currency.Code}' does not match PaymentIntent currency '{intent.Amount.Currency.Code}'.");
        }

        if (intent.Status is PaymentStatus.Voided or PaymentStatus.Failed)
        {
            throw new NonRetryableIntegrationEventException(
                $"PaymentIntent '{intent.Id.Value}' in terminal non-releasable status '{intent.Status}' cannot release escrow.");
        }

        long preSettlementEscrowRefunded = 0L;
        long goodwillRefunded = 0L;
        if (journalEntryRepository is not null)
        {
            IReadOnlyList<JournalEntry> escrowSupportEntries = await journalEntryRepository
                .GetByIdempotencyKeyPrefixAsync($"support-refund-escrow:{subOrder.SubOrderId:N}:", cancellationToken)
                .ConfigureAwait(false);
            preSettlementEscrowRefunded = escrowSupportEntries.Sum(e => e.TotalDebits.MinorUnits);

            IReadOnlyList<JournalEntry> goodwillEntries = await journalEntryRepository
                .GetByIdempotencyKeyPrefixAsync($"support-refund-goodwill:{subOrder.OrderGroupId:N}:", cancellationToken)
                .ConfigureAwait(false);
            goodwillRefunded = goodwillEntries.Sum(e => e.TotalDebits.MinorUnits);
        }

        long remainingSubOrderEscrow = Math.Max(0L, subOrder.TotalMinorUnits - preSettlementEscrowRefunded);
        long effectiveRemainingEscrow = intent.RemainingRefundableAmount.MinorUnits + goodwillRefunded;

        if (remainingSubOrderEscrow == 0)
        {
            PaymentsApplicationTelemetry.ReturnWindowSettlementCompleted(
                logger,
                subOrder.SubOrderId,
                subOrder.StoreId,
                0L,
                0L,
                currency.Code);
            return;
        }

        if (intent.Status is PaymentStatus.Pending or PaymentStatus.Authorized
            || (intent.Status == PaymentStatus.PartiallyCaptured && effectiveRemainingEscrow < remainingSubOrderEscrow))
        {
            throw new InvalidOperationException(
                $"PaymentIntent '{intent.Id.Value}' has not yet captured sufficient funds ({effectiveRemainingEscrow} < {remainingSubOrderEscrow}) for SubOrder '{message.SubOrderId}'.");
        }

        if (effectiveRemainingEscrow < remainingSubOrderEscrow)
        {
            throw new NonRetryableIntegrationEventException(
                $"PaymentIntent '{intent.Id.Value}' remaining escrow ({effectiveRemainingEscrow}) is less than SubOrder '{message.SubOrderId}' remaining total ({remainingSubOrderEscrow}).");
        }

        Result<EscrowSettlementBreakdown> breakdownResult = EscrowSettlementCalculator.Calculate(subOrder, currency);
        if (breakdownResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Failed to calculate escrow settlement for SubOrder '{message.SubOrderId}': {breakdownResult.Error.Code} ({breakdownResult.Error.Description}).");
        }

        EscrowSettlementBreakdown breakdown = breakdownResult.Value;
        long commissionMinorUnits = Math.Min(breakdown.Commission.MinorUnits, remainingSubOrderEscrow);
        long vendorNetMinorUnits = remainingSubOrderEscrow - commissionMinorUnits;

        if (commissionMinorUnits > 0)
        {
            Result<Guid> commissionResult = await chargeCommissionHandler
                .HandleAsync(
                    new ChargeCommissionCommand(
                        subOrder.SubOrderId,
                        subOrder.StoreId,
                        commissionMinorUnits,
                        currency.Code,
                        $"commission:{subOrder.SubOrderId:N}",
                        $"Commission charge for sub-order {subOrder.SubOrderId:D}"),
                    cancellationToken)
                .ConfigureAwait(false);
            if (commissionResult.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Failed to charge commission for SubOrder '{subOrder.SubOrderId}': {commissionResult.Error.Code} ({commissionResult.Error.Description}).");
            }
        }

        if (vendorNetMinorUnits > 0)
        {
            Result<Guid> releaseResult = await releaseEscrowHandler
                .HandleAsync(
                    new ReleaseEscrowCommand(
                        subOrder.SubOrderId,
                        subOrder.StoreId,
                        vendorNetMinorUnits,
                        currency.Code,
                        $"escrow-release:{subOrder.SubOrderId:N}",
                        $"Escrow release for sub-order {subOrder.SubOrderId:D}"),
                    cancellationToken)
                .ConfigureAwait(false);
            if (releaseResult.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Failed to release escrow for SubOrder '{subOrder.SubOrderId}': {releaseResult.Error.Code} ({releaseResult.Error.Description}).");
            }
        }

        PaymentsApplicationTelemetry.ReturnWindowSettlementCompleted(
            logger,
            subOrder.SubOrderId,
            subOrder.StoreId,
            commissionMinorUnits,
            vendorNetMinorUnits,
            currency.Code);
    }
}
