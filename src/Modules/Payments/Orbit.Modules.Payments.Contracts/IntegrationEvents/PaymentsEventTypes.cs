namespace Orbit.Modules.Payments.Contracts.IntegrationEvents;

public static class PaymentsEventTypes
{
    public const string PaymentAuthorized = "payments.payment-authorized";
    public const string PaymentFailed = "payments.payment-failed";
    public const string PaymentCaptured = "payments.payment-captured";
    public const string PaymentVoided = "payments.payment-voided";
    public const string RefundIssued = "payments.refund-issued";
    public const string EscrowReleased = "payments.escrow-released";
    public const string CommissionCharged = "payments.commission-charged";
    public const string VendorBalanceCredited = "payments.vendor-balance-credited";
    public const string LedgerReversalPosted = "payments.ledger-reversal-posted";
    public const string ReconciliationDiscrepancyFound = "payments.reconciliation-discrepancy-found";
    public const string ChargebackOpened = "payments.chargeback-opened";
    public const string PayoutBatchBuilt = "payments.payout-batch-built";
    public const string PayoutBatchApproved = "payments.payout-batch-approved";
    public const string PayoutSent = "payments.payout-sent";
    public const string PayoutFailed = "payments.payout-failed";
    public const string AdTopUpPaid = "payments.ad-top-up-paid";
}
