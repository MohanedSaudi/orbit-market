using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.Disputes.Events;
using Orbit.Modules.Payments.Domain.Ledger.Events;
using Orbit.Modules.Payments.Domain.PaymentIntents.Events;
using Orbit.Modules.Payments.Domain.Payouts.Events;
using Orbit.Modules.Payments.Domain.Reconciliation.Events;

namespace Orbit.Modules.Payments.Infrastructure.Messaging;

internal sealed class PaymentsOutboxEventMapper : IOutboxEventMapper
{
    public OutboxEventDescriptor? Map(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        return domainEvent switch
        {
            PaymentAuthorizedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.PaymentAuthorized,
                new PaymentAuthorizedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.PaymentIntentId.Value,
                    e.OrderGroupId,
                    e.BuyerId,
                    e.AuthorizedAmount.MinorUnits,
                    e.AuthorizedAmount.Currency.Code,
                    e.ProviderReference.ProviderName,
                    e.ProviderReference.TransactionId),
                e.Version),

            PaymentFailedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.PaymentFailed,
                new PaymentFailedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.PaymentIntentId.Value,
                    e.OrderGroupId,
                    e.BuyerId,
                    e.Reason,
                    e.ProviderReference?.ProviderName,
                    e.ProviderReference?.TransactionId),
                e.Version),

            PaymentCapturedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.PaymentCaptured,
                new PaymentCapturedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.PaymentIntentId.Value,
                    e.OrderGroupId,
                    e.BuyerId,
                    e.CapturedAmount.MinorUnits,
                    e.TotalCapturedAmount.MinorUnits,
                    e.CapturedAmount.Currency.Code,
                    e.ProviderReference.ProviderName,
                    e.ProviderReference.TransactionId),
                e.Version),

            PaymentVoidedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.PaymentVoided,
                new PaymentVoidedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.PaymentIntentId.Value,
                    e.OrderGroupId,
                    e.BuyerId,
                    e.Reason),
                e.Version),

            RefundIssuedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.RefundIssued,
                new RefundIssuedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.PaymentIntentId.Value,
                    e.OrderGroupId,
                    e.BuyerId,
                    e.RefundAmount.MinorUnits,
                    e.TotalRefundedAmount.MinorUnits,
                    e.RefundAmount.Currency.Code,
                    e.Reason,
                    e.RefundReference?.ProviderName,
                    e.RefundReference?.TransactionId),
                e.Version),

            EscrowReleasedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.EscrowReleased,
                new EscrowReleasedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.JournalEntryId.Value,
                    e.SubOrderId,
                    e.VendorId,
                    e.Amount.MinorUnits,
                    e.Amount.Currency.Code),
                e.Version),

            CommissionChargedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.CommissionCharged,
                new CommissionChargedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.JournalEntryId.Value,
                    e.SubOrderId,
                    e.VendorId,
                    e.CommissionAmount.MinorUnits,
                    e.CommissionAmount.Currency.Code),
                e.Version),

            VendorBalanceCreditedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.VendorBalanceCredited,
                new VendorBalanceCreditedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.JournalEntryId.Value,
                    e.VendorId,
                    e.Amount.MinorUnits,
                    e.Amount.Currency.Code),
                e.Version),

            LedgerReversalPostedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.LedgerReversalPosted,
                new LedgerReversalPostedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ReversalEntryId.Value,
                    e.ReversedEntryId.Value,
                    e.Amount.MinorUnits,
                    e.Amount.Currency.Code,
                    e.Reason),
                e.Version),

            ReconciliationDiscrepancyFoundDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.ReconciliationDiscrepancyFound,
                new ReconciliationDiscrepancyFoundIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ReconciliationRunId.Value,
                    e.ReportDate,
                    e.ProviderName,
                    e.Currency.Code,
                    e.DiscrepancyCount,
                    e.LedgerNetMinorUnits,
                    e.ProviderNetMinorUnits,
                    e.TotalAbsoluteVarianceMinorUnits),
                e.Version),

            ChargebackOpenedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.ChargebackOpened,
                new ChargebackOpenedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ChargebackId.Value,
                    e.PaymentIntentId.Value,
                    e.OrderGroupId,
                    e.SubOrderId,
                    e.VendorId,
                    e.DisputedAmount.MinorUnits,
                    e.DisputedAmount.Currency.Code,
                    e.ProviderDisputeReference.ProviderName,
                    e.ProviderDisputeReference.TransactionId,
                    e.ReasonCode,
                    e.Reason),
                e.Version),

            PayoutBatchBuiltDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.PayoutBatchBuilt,
                new PayoutBatchBuiltIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.PayoutBatchId.Value,
                    e.IdempotencyKey,
                    e.TotalAmount.MinorUnits,
                    e.TotalAmount.Currency.Code,
                    e.LineCount,
                    e.SkippedCount),
                e.Version),

            PayoutBatchApprovedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.PayoutBatchApproved,
                new PayoutBatchApprovedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.PayoutBatchId.Value,
                    e.IdempotencyKey,
                    e.ReviewedBy,
                    e.ApprovedBy,
                    e.TotalAmount.MinorUnits,
                    e.TotalAmount.Currency.Code,
                    e.LineCount),
                e.Version),

            PayoutSentDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.PayoutSent,
                new PayoutSentIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.PayoutBatchId.Value,
                    e.PayoutLineId.Value,
                    e.VendorId,
                    e.BankAccountId.Value,
                    e.Amount.MinorUnits,
                    e.Amount.Currency.Code,
                    e.BankTransferReference),
                e.Version),

            PayoutFailedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.PayoutFailed,
                new PayoutFailedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.PayoutBatchId.Value,
                    e.PayoutLineId.Value,
                    e.VendorId,
                    e.BankAccountId.Value,
                    e.Amount.MinorUnits,
                    e.Amount.Currency.Code,
                    e.FailureReason),
                e.Version),

            AdTopUpPaidDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.AdTopUpPaid,
                new AdTopUpPaidIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.TopUpId,
                    e.StoreId,
                    e.Amount.MinorUnits,
                    e.Amount.Currency.Code,
                    e.PaymentIntentId),
                e.Version),

            AdTopUpPaymentCapturedDomainEvent e => OutboxEventDescriptor.Create(
                PaymentsEventTypes.AdTopUpPaid,
                new AdTopUpPaidIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.TopUpId,
                    e.StoreId,
                    e.Amount.MinorUnits,
                    e.Amount.Currency.Code,
                    e.PaymentIntentId.Value),
                e.Version),

            _ => null,
        };
    }
}
