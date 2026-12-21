using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Domain.Reconciliation;

namespace Orbit.Modules.Payments.Application.Abstractions;

internal static partial class PaymentsApplicationTelemetry
{
    public const string SourceName = "Orbit.Payments";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    public static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> PaymentOperations = Meter.CreateCounter<long>(
        "orbit.payments.operations",
        unit: "{operation}",
        description: "Payments application command outcomes by operation.");

    public static readonly Counter<long> WebhookProcessing = Meter.CreateCounter<long>(
        "orbit.payments.webhooks.processed",
        unit: "{webhook}",
        description: "Provider webhook processing outcomes (processed, duplicate, failed).");

    public static readonly Counter<long> PayoutExports = Meter.CreateCounter<long>(
        "orbit.payments.payout_exports",
        unit: "{export}",
        description: "R1 manual vendor payout CSV exports executed by Finance.");

    public static readonly Counter<long> TrialBalanceQueries = Meter.CreateCounter<long>(
        "orbit.payments.trial_balance.queries",
        unit: "{query}",
        description: "As-of trial balance queries executed directly against the ledger.");

    public static readonly Counter<long> ReconciliationRuns = Meter.CreateCounter<long>(
        "orbit.payments.reconciliation.runs",
        unit: "{run}",
        description: "Daily provider-to-ledger reconciliation runs by outcome.");

    public static readonly Counter<long> ReconciliationDiscrepancies = Meter.CreateCounter<long>(
        "orbit.payments.reconciliation.discrepancies",
        unit: "{discrepancy}",
        description: "Total provider-to-ledger reconciliation discrepancies detected.");

    public static readonly Counter<long> VendorPayoutHoldEvents = Meter.CreateCounter<long>(
        "orbit.payments.vendor_payout_holds.events",
        unit: "{event}",
        description: "VendorSuspended/VendorReinstated payout hold events processed.");

    public static readonly Counter<long> DisputeOperations = Meter.CreateCounter<long>(
        "orbit.payments.disputes.operations",
        unit: "{operation}",
        description: "Chargeback dispute operations (open_chargeback, submit_evidence).");

    public static readonly Counter<long> SupportRefundDecisions = Meter.CreateCounter<long>(
        "orbit.payments.support_refunds.decisions",
        unit: "{decision}",
        description: "Support refund and goodwill workflow decisions by status and funding source.");

    public static readonly Counter<long> CommissionOperations = Meter.CreateCounter<long>(
        "orbit.payments.commission.operations",
        unit: "{operation}",
        description: "Dynamic commission rate configuration, resolution, and vendor profile sync operations.");

    public static readonly Counter<long> PayoutBatchOperations = Meter.CreateCounter<long>(
        "orbit.payments.payout_batches.operations",
        unit: "{operation}",
        description: "Four-eyes payout batch lifecycle operations (build, review, approve, send).");

    public static readonly Counter<long> PayoutLinesProcessed = Meter.CreateCounter<long>(
        "orbit.payments.payout_lines.processed",
        unit: "{line}",
        description: "Vendor payout line outcomes (sent, failed, restored).");

    public static readonly Counter<long> AdLedgerOperations = Meter.CreateCounter<long>(
        "orbit.payments.ads.operations",
        unit: "{operation}",
        description: "Ad wallet top-up and ad revenue recognition ledger operations.");

    [LoggerMessage(
        EventId = 4601,
        Level = LogLevel.Information,
        Message = "Payment operation completed. Operation={Operation} PaymentIntentId={PaymentIntentId} Status={Status}")]
    public static partial void PaymentOperationCompleted(
        ILogger logger,
        string operation,
        Guid paymentIntentId,
        string status);

    [LoggerMessage(
        EventId = 4602,
        Level = LogLevel.Information,
        Message = "Processed provider webhook. Provider={Provider} EventType={EventType} PaymentIntentId={PaymentIntentId} Outcome={Outcome}")]
    public static partial void WebhookProcessed(
        ILogger logger,
        string provider,
        string eventType,
        Guid paymentIntentId,
        string outcome);

    [LoggerMessage(
        EventId = 4603,
        Level = LogLevel.Warning,
        Message = "Provider webhook processing failed. Provider={Provider} EventType={EventType} PaymentIntentId={PaymentIntentId} ErrorCode={ErrorCode}")]
    public static partial void WebhookProcessingFailed(
        ILogger logger,
        string provider,
        string eventType,
        Guid paymentIntentId,
        string errorCode);

    [LoggerMessage(
        EventId = 4604,
        Level = LogLevel.Information,
        Message = "Processed OrderCancelled for SubOrder={SubOrderId} PaymentIntentId={PaymentIntentId} Action={Action} Status={Status}")]
    public static partial void OrderCancelledProcessed(
        ILogger logger,
        Guid subOrderId,
        Guid paymentIntentId,
        string action,
        PaymentStatus status);

    [LoggerMessage(
        EventId = 4605,
        Level = LogLevel.Warning,
        Message = "Deferred auth void for partial multi-vendor OrderCancelled. SubOrder={SubOrderId} PaymentIntentId={PaymentIntentId} CancelledMinorUnits={CancelledMinorUnits} TotalIntentMinorUnits={TotalIntentMinorUnits}")]
    public static partial void OrderCancelledDeferred(
        ILogger logger,
        Guid subOrderId,
        Guid paymentIntentId,
        long cancelledMinorUnits,
        long totalIntentMinorUnits);

    [LoggerMessage(
        EventId = 4606,
        Level = LogLevel.Information,
        Message = "Captured payment on ShipmentCreated. ShipmentId={ShipmentId} SubOrderId={SubOrderId} PaymentIntentId={PaymentIntentId} AmountMinorUnits={AmountMinorUnits} Status={Status}")]
    public static partial void ShipmentCaptureCompleted(
        ILogger logger,
        Guid shipmentId,
        Guid subOrderId,
        Guid paymentIntentId,
        long amountMinorUnits,
        PaymentStatus status);

    [LoggerMessage(
        EventId = 4607,
        Level = LogLevel.Information,
        Message = "Skipped capture on ShipmentCreated. ShipmentId={ShipmentId} SubOrderId={SubOrderId} PaymentIntentId={PaymentIntentId} Reason={Reason}")]
    public static partial void ShipmentCaptureSkipped(
        ILogger logger,
        Guid shipmentId,
        Guid subOrderId,
        Guid paymentIntentId,
        string reason);

    [LoggerMessage(
        EventId = 4608,
        Level = LogLevel.Information,
        Message = "Posted commission charge. SubOrderId={SubOrderId} VendorId={VendorId} JournalEntryId={JournalEntryId} CommissionMinorUnits={CommissionMinorUnits} Currency={CurrencyCode}")]
    public static partial void CommissionCharged(
        ILogger logger,
        Guid subOrderId,
        Guid vendorId,
        Guid journalEntryId,
        long commissionMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 4609,
        Level = LogLevel.Information,
        Message = "Posted escrow release. SubOrderId={SubOrderId} VendorId={VendorId} JournalEntryId={JournalEntryId} ReleaseMinorUnits={ReleaseMinorUnits} Currency={CurrencyCode}")]
    public static partial void EscrowReleased(
        ILogger logger,
        Guid subOrderId,
        Guid vendorId,
        Guid journalEntryId,
        long releaseMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 4610,
        Level = LogLevel.Information,
        Message = "Settled closed return window. SubOrderId={SubOrderId} VendorId={VendorId} CommissionMinorUnits={CommissionMinorUnits} VendorNetMinorUnits={VendorNetMinorUnits} Currency={CurrencyCode}")]
    public static partial void ReturnWindowSettlementCompleted(
        ILogger logger,
        Guid subOrderId,
        Guid vendorId,
        long commissionMinorUnits,
        long vendorNetMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 4611,
        Level = LogLevel.Information,
        Message = "Updated vendor payout bank details. VendorId={VendorId} BankAccountId={BankAccountId} MaskedIban={MaskedIban} Currency={CurrencyCode} CoolingOffUntil={CoolingOffUntil}")]
    public static partial void BankDetailsChanged(
        ILogger logger,
        Guid vendorId,
        Guid bankAccountId,
        string maskedIban,
        string currencyCode,
        DateTimeOffset coolingOffUntil);

    [LoggerMessage(
        EventId = 4612,
        Level = LogLevel.Information,
        Message = "Exported R1 manual vendor payout CSV. Currency={CurrencyCode} AsOfUtc={AsOfUtc} EligibleCount={EligibleCount} BlockedCoolingOffCount={BlockedCoolingOffCount} MissingBankAccountCount={MissingBankAccountCount} TotalEligibleMinorUnits={TotalEligibleMinorUnits}")]
    public static partial void ManualPayoutCsvExported(
        ILogger logger,
        string currencyCode,
        DateTimeOffset asOfUtc,
        int eligibleCount,
        int blockedCoolingOffCount,
        int missingBankAccountCount,
        long totalEligibleMinorUnits);

    [LoggerMessage(
        EventId = 4613,
        Level = LogLevel.Information,
        Message = "Computed ledger trial balance. Currency={CurrencyCode} AsOfUtc={AsOfUtc} AccountCount={AccountCount} TotalDebitsMinorUnits={TotalDebitsMinorUnits} TotalCreditsMinorUnits={TotalCreditsMinorUnits}")]
    public static partial void TrialBalanceComputed(
        ILogger logger,
        string currencyCode,
        DateTimeOffset asOfUtc,
        int accountCount,
        long totalDebitsMinorUnits,
        long totalCreditsMinorUnits);

    [LoggerMessage(
        EventId = 4614,
        Level = LogLevel.Error,
        Message = "Imbalanced ledger trial balance detected. Currency={CurrencyCode} AsOfUtc={AsOfUtc} TotalDebitsMinorUnits={TotalDebitsMinorUnits} TotalCreditsMinorUnits={TotalCreditsMinorUnits}")]
    public static partial void TrialBalanceImbalanced(
        ILogger logger,
        string currencyCode,
        DateTimeOffset asOfUtc,
        long totalDebitsMinorUnits,
        long totalCreditsMinorUnits);

    [LoggerMessage(
        EventId = 4615,
        Level = LogLevel.Information,
        Message = "Completed daily reconciliation. RunId={ReconciliationRunId} ReportDate={ReportDate} Provider={ProviderName} Currency={CurrencyCode} Status={Status} LedgerItems={LedgerItemCount} ProviderItems={ProviderItemCount} DiscrepancyCount={DiscrepancyCount}")]
    public static partial void ReconciliationCompleted(
        ILogger logger,
        Guid reconciliationRunId,
        DateOnly reportDate,
        string providerName,
        string currencyCode,
        ReconciliationStatus status,
        int ledgerItemCount,
        int providerItemCount,
        int discrepancyCount);

    [LoggerMessage(
        EventId = 4616,
        Level = LogLevel.Warning,
        Message = "Reconciliation discrepancies detected. RunId={ReconciliationRunId} ReportDate={ReportDate} Provider={ProviderName} Currency={CurrencyCode} DiscrepancyCount={DiscrepancyCount} LedgerNetMinorUnits={LedgerNetMinorUnits} ProviderNetMinorUnits={ProviderNetMinorUnits}")]
    public static partial void ReconciliationDiscrepanciesDetected(
        ILogger logger,
        Guid reconciliationRunId,
        DateOnly reportDate,
        string providerName,
        string currencyCode,
        int discrepancyCount,
        long ledgerNetMinorUnits,
        long providerNetMinorUnits);

    [LoggerMessage(
        EventId = 4617,
        Level = LogLevel.Information,
        Message = "Daily reconciliation Hangfire job completed. ReportDate={ReportDate} RunsExecuted={RunsExecuted} TotalDiscrepanciesFound={TotalDiscrepanciesFound}")]
    public static partial void ReconciliationJobCompleted(
        ILogger logger,
        DateOnly reportDate,
        int runsExecuted,
        int totalDiscrepanciesFound);

    [LoggerMessage(
        EventId = 4618,
        Level = LogLevel.Warning,
        Message = "Placed payout and escrow hold for suspended vendor. VendorId={VendorId} EventId={EventId} Reason={Reason}")]
    public static partial void VendorPayoutHeld(
        ILogger logger,
        Guid vendorId,
        Guid eventId,
        string reason);

    [LoggerMessage(
        EventId = 4619,
        Level = LogLevel.Information,
        Message = "Released payout and escrow hold for reinstated vendor. VendorId={VendorId} EventId={EventId}")]
    public static partial void VendorPayoutHoldReleased(
        ILogger logger,
        Guid vendorId,
        Guid eventId);

    [LoggerMessage(
        EventId = 4620,
        Level = LogLevel.Information,
        Message = "Ignored stale vendor event. EventType={EventType} EventId={EventId} VendorId={VendorId} IncomingVersion={IncomingVersion} CurrentVersion={CurrentVersion}")]
    public static partial void StaleVendorEventIgnored(
        ILogger logger,
        string eventType,
        Guid eventId,
        Guid vendorId,
        long incomingVersion,
        long currentVersion);

    [LoggerMessage(
        EventId = 4621,
        Level = LogLevel.Information,
        Message = "Processed LineCancelled for SubOrder={SubOrderId} OrderLine={OrderLineId} PaymentIntentId={PaymentIntentId} Action={Action} Status={Status}")]
    public static partial void LineCancelledProcessed(
        ILogger logger,
        Guid subOrderId,
        Guid orderLineId,
        Guid paymentIntentId,
        string action,
        PaymentStatus status);

    [LoggerMessage(
        EventId = 4622,
        Level = LogLevel.Warning,
        Message = "Deferred auth void for partial LineCancelled. SubOrder={SubOrderId} OrderLine={OrderLineId} PaymentIntentId={PaymentIntentId} CancelledMinorUnits={CancelledMinorUnits} TotalIntentMinorUnits={TotalIntentMinorUnits}")]
    public static partial void LineCancelledDeferred(
        ILogger logger,
        Guid subOrderId,
        Guid orderLineId,
        Guid paymentIntentId,
        long cancelledMinorUnits,
        long totalIntentMinorUnits);

    [LoggerMessage(
        EventId = 4623,
        Level = LogLevel.Information,
        Message = "Posted mirror ledger reversal. ReversalEntryId={ReversalEntryId} ReversedEntryId={ReversedEntryId} AmountMinorUnits={AmountMinorUnits} Currency={CurrencyCode}")]
    public static partial void LedgerEntryReversed(
        ILogger logger,
        Guid reversalEntryId,
        Guid reversedEntryId,
        long amountMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 4624,
        Level = LogLevel.Information,
        Message = "Posted return settlement reversal. ReturnRequestId={ReturnRequestId} SubOrderId={SubOrderId} VendorId={VendorId} JournalEntryId={JournalEntryId} RefundMinorUnits={RefundMinorUnits} CommissionReversalMinorUnits={CommissionReversalMinorUnits} VendorDebitMinorUnits={VendorDebitMinorUnits} Currency={CurrencyCode}")]
    public static partial void ReturnReversalPosted(
        ILogger logger,
        Guid returnRequestId,
        Guid subOrderId,
        Guid vendorId,
        Guid journalEntryId,
        long refundMinorUnits,
        long commissionReversalMinorUnits,
        long vendorDebitMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 4625,
        Level = LogLevel.Information,
        Message = "Processed ReturnCompleted. ReturnRequestId={ReturnRequestId} SubOrderId={SubOrderId} PaymentIntentId={PaymentIntentId} Mode={Mode} RefundMinorUnits={RefundMinorUnits} CommissionReversalMinorUnits={CommissionReversalMinorUnits} VendorDebitMinorUnits={VendorDebitMinorUnits} Currency={CurrencyCode}")]
    public static partial void ReturnCompletedProcessed(
        ILogger logger,
        Guid returnRequestId,
        Guid subOrderId,
        Guid paymentIntentId,
        string mode,
        long refundMinorUnits,
        long commissionReversalMinorUnits,
        long vendorDebitMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 4626,
        Level = LogLevel.Warning,
        Message = "Opened chargeback and placed vendor payout hold. ChargebackId={ChargebackId} SubOrderId={SubOrderId} VendorId={VendorId} DisputedMinorUnits={DisputedMinorUnits} Currency={CurrencyCode} ReasonCode={ReasonCode} HoldJournalEntryId={HoldJournalEntryId}")]
    public static partial void ChargebackOpened(
        ILogger logger,
        Guid chargebackId,
        Guid subOrderId,
        Guid vendorId,
        long disputedMinorUnits,
        string currencyCode,
        string reasonCode,
        Guid holdJournalEntryId);

    [LoggerMessage(
        EventId = 4627,
        Level = LogLevel.Information,
        Message = "Submitted chargeback evidence. ChargebackId={ChargebackId} EvidenceId={EvidenceId} EvidenceType={EvidenceType} SubmittedBy={SubmittedBy}")]
    public static partial void ChargebackEvidenceSubmitted(
        ILogger logger,
        Guid chargebackId,
        Guid evidenceId,
        string evidenceType,
        Guid submittedBy);

    [LoggerMessage(
        EventId = 4628,
        Level = LogLevel.Information,
        Message = "Audited support refund decision. SupportRefundRequestId={SupportRefundRequestId} SubOrderId={SubOrderId} Decision={Decision} ActorId={ActorId} ActorRole={ActorRole} AmountMinorUnits={AmountMinorUnits} Currency={CurrencyCode} FundingSource={FundingSource}")]
    public static partial void SupportRefundDecisionAudited(
        ILogger logger,
        Guid supportRefundRequestId,
        Guid subOrderId,
        string decision,
        Guid actorId,
        string actorRole,
        long amountMinorUnits,
        string currencyCode,
        string fundingSource);

    [LoggerMessage(
        EventId = 4629,
        Level = LogLevel.Information,
        Message = "Updated category commission rate. CategoryId={CategoryId} BaseRate={BaseRate} MinItemFeeMinorUnits={MinItemFeeMinorUnits} Currency={CurrencyCode} ActorId={ActorId}")]
    public static partial void CategoryCommissionRateSet(
        ILogger logger,
        Guid categoryId,
        decimal baseRate,
        long minItemFeeMinorUnits,
        string currencyCode,
        Guid actorId);

    [LoggerMessage(
        EventId = 4630,
        Level = LogLevel.Information,
        Message = "Updated vendor commission profile. VendorId={VendorId} ChangeKind={ChangeKind} NewValue={NewValue} ReductionRate={ReductionRate} EventId={EventId}")]
    public static partial void VendorCommissionProfileUpdated(
        ILogger logger,
        Guid vendorId,
        string changeKind,
        string newValue,
        decimal reductionRate,
        Guid eventId);

    [LoggerMessage(
        EventId = 4631,
        Level = LogLevel.Information,
        Message = "Built vendor payout batch. PayoutBatchId={PayoutBatchId} IdempotencyKey={IdempotencyKey} Currency={CurrencyCode} TotalMinorUnits={TotalMinorUnits} LineCount={LineCount} SkippedCount={SkippedCount}")]
    public static partial void PayoutBatchBuilt(
        ILogger logger,
        Guid payoutBatchId,
        string idempotencyKey,
        string currencyCode,
        long totalMinorUnits,
        int lineCount,
        int skippedCount);

    [LoggerMessage(
        EventId = 4632,
        Level = LogLevel.Information,
        Message = "Reviewed vendor payout batch. PayoutBatchId={PayoutBatchId} ReviewerId={ReviewerId} LineCount={LineCount} TotalMinorUnits={TotalMinorUnits} Currency={CurrencyCode}")]
    public static partial void PayoutBatchReviewed(
        ILogger logger,
        Guid payoutBatchId,
        Guid reviewerId,
        int lineCount,
        long totalMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 4633,
        Level = LogLevel.Information,
        Message = "Approved vendor payout batch under four-eyes step-up MFA. PayoutBatchId={PayoutBatchId} ReviewerId={ReviewerId} ApproverId={ApproverId} LineCount={LineCount} TotalMinorUnits={TotalMinorUnits} Currency={CurrencyCode}")]
    public static partial void PayoutBatchApproved(
        ILogger logger,
        Guid payoutBatchId,
        Guid reviewerId,
        Guid approverId,
        int lineCount,
        long totalMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 4634,
        Level = LogLevel.Information,
        Message = "Dispatched vendor payout batch. PayoutBatchId={PayoutBatchId} IdempotencyKey={IdempotencyKey} Provider={ProviderName} Status={Status} SentCount={SentCount} FailedCount={FailedCount} Currency={CurrencyCode}")]
    public static partial void PayoutBatchDispatched(
        ILogger logger,
        Guid payoutBatchId,
        string idempotencyKey,
        string providerName,
        PayoutBatchStatus status,
        int sentCount,
        int failedCount,
        string currencyCode);

    [LoggerMessage(
        EventId = 4635,
        Level = LogLevel.Warning,
        Message = "Finance alert: payout line failed; vendor balance restored via ledger reversal. PayoutBatchId={PayoutBatchId} PayoutLineId={PayoutLineId} VendorId={VendorId} ReversalJournalEntryId={ReversalJournalEntryId} AmountMinorUnits={AmountMinorUnits} Currency={CurrencyCode} FailureReason={FailureReason}")]
    public static partial void PayoutFailedBalanceRestored(
        ILogger logger,
        Guid payoutBatchId,
        Guid payoutLineId,
        Guid vendorId,
        Guid reversalJournalEntryId,
        long amountMinorUnits,
        string currencyCode,
        string failureReason);

    [LoggerMessage(
        EventId = 4636,
        Level = LogLevel.Information,
        Message = "Nightly BuildPayoutBatch Hangfire job completed. BatchDate={BatchDate} BatchesCreated={BatchesCreated} BatchesReused={BatchesReused} CurrenciesSkippedNoEligibleVendors={CurrenciesSkippedNoEligibleVendors}")]
    public static partial void BuildPayoutBatchJobCompleted(
        ILogger logger,
        DateOnly batchDate,
        int batchesCreated,
        int batchesReused,
        int currenciesSkippedNoEligibleVendors);

    [LoggerMessage(
        EventId = 4637,
        Level = LogLevel.Information,
        Message = "Posted ad wallet top-up. TopUpId={TopUpId} StoreId={StoreId} PaymentIntentId={PaymentIntentId} JournalEntryId={JournalEntryId} AmountMinorUnits={AmountMinorUnits} Currency={CurrencyCode}")]
    public static partial void AdTopUpPosted(
        ILogger logger,
        Guid topUpId,
        Guid storeId,
        Guid paymentIntentId,
        Guid journalEntryId,
        long amountMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 4638,
        Level = LogLevel.Information,
        Message = "Recognized ad revenue. ReferenceType={ReferenceType} ReferenceId={ReferenceId} StoreId={StoreId} JournalEntryId={JournalEntryId} AmountMinorUnits={AmountMinorUnits} Currency={CurrencyCode}")]
    public static partial void AdRevenueRecognized(
        ILogger logger,
        string referenceType,
        string referenceId,
        Guid storeId,
        Guid journalEntryId,
        long amountMinorUnits,
        string currencyCode);

    [LoggerMessage(
        EventId = 4639,
        Level = LogLevel.Information,
        Message = "Skipped duplicate ad ledger event. ReferenceType={ReferenceType} ReferenceId={ReferenceId} IdempotencyKey={IdempotencyKey}")]
    public static partial void AdLedgerEventSkipped(
        ILogger logger,
        string referenceType,
        string referenceId,
        string idempotencyKey);
}
