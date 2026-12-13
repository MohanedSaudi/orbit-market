using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Disputes;

internal static class DisputeErrors
{
    public static readonly Error InvalidOrderGroupId =
        Error.Validation("Disputes.InvalidOrderGroupId", "Order group identifier cannot be empty.");

    public static readonly Error InvalidSubOrderId =
        Error.Validation("Disputes.InvalidSubOrderId", "Sub-order identifier cannot be empty.");

    public static readonly Error InvalidBuyerId =
        Error.Validation("Disputes.InvalidBuyerId", "Buyer identifier cannot be empty.");

    public static readonly Error InvalidVendorId =
        Error.Validation("Disputes.InvalidVendorId", "Vendor identifier cannot be empty.");

    public static readonly Error InvalidActorId =
        Error.Validation("Disputes.InvalidActorId", "Actor identifier cannot be empty.");

    public static readonly Error InvalidActorRole =
        Error.Validation("Disputes.InvalidActorRole", "Actor role is required.");

    public static readonly Error InvalidDisputedAmount =
        Error.Validation("Disputes.InvalidDisputedAmount", "Disputed amount must be strictly positive.");

    public static readonly Error InvalidRefundAmount =
        Error.Validation("Disputes.InvalidRefundAmount", "Support refund amount must be strictly positive.");

    public static readonly Error InvalidAgentLimit =
        Error.Validation("Disputes.InvalidAgentLimit", "Configured agent refund limit cannot be negative.");

    public static readonly Error CurrencyMismatch =
        Error.Validation("Disputes.CurrencyMismatch", "Amounts must share the same ISO-4217 currency.");

    public static readonly Error ReasonCodeRequired =
        Error.Validation("Disputes.ReasonCodeRequired", "Chargeback reason code is required.");

    public static readonly Error ReasonRequired =
        Error.Validation("Disputes.ReasonRequired", "A reason is required and must not exceed the maximum length.");

    public static readonly Error InvalidEvidenceDueDate =
        Error.Validation("Disputes.InvalidEvidenceDueDate", "Evidence due date cannot be in the past.");

    public static readonly Error InvalidEvidenceType =
        Error.Validation("Disputes.InvalidEvidenceType", "Evidence type is required.");

    public static readonly Error InvalidEvidenceSummary =
        Error.Validation("Disputes.InvalidEvidenceSummary", "Evidence summary is required.");

    public static readonly Error InvalidDocumentUri =
        Error.Validation("Disputes.InvalidDocumentUri", "Evidence document URI exceeds maximum length or is invalid.");

    public static readonly Error EvidenceDeadlinePassed =
        Error.Conflict("Disputes.EvidenceDeadlinePassed", "Chargeback evidence submission deadline has passed.");

    public static readonly Error ChargebackClosed =
        Error.Conflict("Disputes.ChargebackClosed", "Cannot submit evidence for a resolved chargeback.");

    public static readonly Error HoldJournalEntryAlreadyAttached =
        Error.Conflict("Disputes.HoldJournalEntryAlreadyAttached", "A different payout hold journal entry is already attached to this chargeback.");

    public static readonly Error ChargebackNotFound =
        Error.NotFound("Disputes.ChargebackNotFound", "Chargeback was not found.");

    public static readonly Error DisputedAmountExceedsCaptured =
        Error.Conflict("Disputes.DisputedAmountExceedsCaptured", "Total disputed chargeback amount cannot exceed the payment intent captured amount.");

    public static readonly Error PaymentNotCaptured =
        Error.Conflict("Disputes.PaymentNotCaptured", "Payment intent has no captured funds to dispute or refund.");

    public static readonly Error UseCancelFlow =
        Error.Conflict("Disputes.UseCancelFlow", "Order has not been delivered yet; use the cancellation flow instead of a support refund.");

    public static readonly Error OrderNotEligibleForSupportRefund =
        Error.Conflict("Disputes.OrderNotEligibleForSupportRefund", "Order is not in a refundable state for support refund processing.");

    public static readonly Error SupportRefundNotFound =
        Error.NotFound("Disputes.SupportRefundNotFound", "Support refund request was not found.");

    public static readonly Error SupportRefundNotPending =
        Error.Conflict("Disputes.SupportRefundNotPending", "Support refund request is not awaiting approval.");

    public static readonly Error SupportRefundNotApproved =
        Error.Conflict("Disputes.SupportRefundNotApproved", "Support refund request must be approved before execution.");

    public static readonly Error SelfApprovalForbidden =
        Error.Forbidden("Disputes.SelfApprovalForbidden", "The actor who opened a support refund request cannot approve it.");

    public static readonly Error InsufficientApprovalRole =
        Error.Forbidden("Disputes.InsufficientApprovalRole", "Actor role is not authorized to decide this support refund escalation.");

    public static readonly Error RejectionReasonRequired =
        Error.Validation("Disputes.RejectionReasonRequired", "A rejection reason is required.");

    public static readonly Error SubOrderNotFound =
        Error.NotFound("Disputes.SubOrderNotFound", "Sub-order was not found.");

    public static readonly Error SubOrderMismatch =
        Error.Validation("Disputes.SubOrderMismatch", "Sub-order details do not match the payment intent or vendor.");
}
