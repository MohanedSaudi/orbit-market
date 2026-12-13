using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Domain.Disputes;

/// <summary>
/// Support refund workflow aggregate implementing <c>02-order-flows.md §6.1</c>:
/// pre-delivery redirects to cancel flow; delivered in-window refunds auto-approve within
/// policy agent limits or escalate to distinct senior support; post-window refunds escalate
/// to Finance and post to platform goodwill expense. Every decision is immutably audited.
/// </summary>
internal sealed class SupportRefundRequest : AggregateRoot<SupportRefundRequestId>
{
    public const int MaxReasonLength = 500;
    public const int MaxRoleLength = 64;

    private readonly List<SupportRefundAuditEntry> _auditEntries = [];

    private SupportRefundRequest(
        SupportRefundRequestId id,
        PaymentIntentId paymentIntentId,
        Guid orderGroupId,
        Guid subOrderId,
        Guid buyerId,
        Guid vendorId,
        Money refundAmount,
        Money agentLimitAtRequest,
        SupportRefundFundingSource fundingSource,
        SupportRefundStatus status,
        string reason,
        Guid requestedBy,
        string requestedByRole,
        Guid? approvedBy,
        string? approvedByRole,
        DateTimeOffset? approvedAt,
        DateTimeOffset createdAt)
        : base(id)
    {
        PaymentIntentId = paymentIntentId;
        OrderGroupId = orderGroupId;
        SubOrderId = subOrderId;
        BuyerId = buyerId;
        VendorId = vendorId;
        RefundAmount = refundAmount;
        AgentLimitAtRequest = agentLimitAtRequest;
        FundingSource = fundingSource;
        Status = status;
        Reason = reason;
        RequestedBy = requestedBy;
        RequestedByRole = requestedByRole;
        ApprovedBy = approvedBy;
        ApprovedByRole = approvedByRole;
        ApprovedAt = approvedAt;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    private SupportRefundRequest()
    {
        PaymentIntentId = PaymentIntentId.From(Guid.Empty);
        RefundAmount = Money.Zero(Currency.Egp);
        AgentLimitAtRequest = Money.Zero(Currency.Egp);
        Reason = string.Empty;
        RequestedByRole = string.Empty;
    }

    public PaymentIntentId PaymentIntentId { get; private set; }

    public Guid OrderGroupId { get; private set; }

    public Guid SubOrderId { get; private set; }

    public Guid BuyerId { get; private set; }

    public Guid VendorId { get; private set; }

    public Money RefundAmount { get; private set; }

    public Money AgentLimitAtRequest { get; private set; }

    public SupportRefundFundingSource FundingSource { get; private set; }

    public SupportRefundStatus Status { get; private set; }

    public string Reason { get; private set; }

    public Guid RequestedBy { get; private set; }

    public string RequestedByRole { get; private set; }

    public Guid? ApprovedBy { get; private set; }

    public string? ApprovedByRole { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public Guid? RejectedBy { get; private set; }

    public string? RejectionReason { get; private set; }

    public DateTimeOffset? RejectedAt { get; private set; }

    public JournalEntryId? RefundJournalEntryId { get; private set; }

    public ProviderReference? RefundProviderReference { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<SupportRefundAuditEntry> AuditEntries => _auditEntries.AsReadOnly();

    public static Result<SupportRefundRequest> Open(
        PaymentIntentId paymentIntentId,
        Guid orderGroupId,
        Guid subOrderId,
        Guid buyerId,
        Guid vendorId,
        Money refundAmount,
        Money agentLimit,
        SupportRefundOrderEligibility orderEligibility,
        string reason,
        Guid requestedBy,
        string requestedByRole,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(paymentIntentId);
        ArgumentNullException.ThrowIfNull(refundAmount);
        ArgumentNullException.ThrowIfNull(agentLimit);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (orderGroupId == Guid.Empty)
        {
            return DisputeErrors.InvalidOrderGroupId;
        }

        if (subOrderId == Guid.Empty)
        {
            return DisputeErrors.InvalidSubOrderId;
        }

        if (buyerId == Guid.Empty)
        {
            return DisputeErrors.InvalidBuyerId;
        }

        if (vendorId == Guid.Empty)
        {
            return DisputeErrors.InvalidVendorId;
        }

        if (requestedBy == Guid.Empty)
        {
            return DisputeErrors.InvalidActorId;
        }

        string normalizedRole = requestedByRole?.Trim() ?? string.Empty;
        if (normalizedRole.Length == 0 || normalizedRole.Length > MaxRoleLength)
        {
            return DisputeErrors.InvalidActorRole;
        }

        if (refundAmount.MinorUnits <= 0)
        {
            return DisputeErrors.InvalidRefundAmount;
        }

        if (agentLimit.MinorUnits < 0)
        {
            return DisputeErrors.InvalidAgentLimit;
        }

        if (refundAmount.Currency != agentLimit.Currency)
        {
            return DisputeErrors.CurrencyMismatch;
        }

        string normalizedReason = reason?.Trim() ?? string.Empty;
        if (normalizedReason.Length == 0 || normalizedReason.Length > MaxReasonLength)
        {
            return DisputeErrors.ReasonRequired;
        }

        if (orderEligibility == SupportRefundOrderEligibility.NotDelivered)
        {
            return DisputeErrors.UseCancelFlow;
        }

        if (orderEligibility == SupportRefundOrderEligibility.Ineligible)
        {
            return DisputeErrors.OrderNotEligibleForSupportRefund;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        SupportRefundRequestId id = SupportRefundRequestId.New(timeProvider);

        SupportRefundFundingSource fundingSource;
        SupportRefundStatus initialStatus;
        SupportRefundAuditAction routingAction;
        string routingNote;
        Guid? approvedBy = null;
        string? approvedByRole = null;
        DateTimeOffset? approvedAt = null;

        if (orderEligibility == SupportRefundOrderEligibility.WindowClosed)
        {
            fundingSource = SupportRefundFundingSource.PlatformGoodwillExpense;
            initialStatus = SupportRefundStatus.PendingFinanceApproval;
            routingAction = SupportRefundAuditAction.EscalatedToFinance;
            routingNote = "Return window closed; escalated to Finance as platform goodwill expense refund.";
        }
        else if (refundAmount.MinorUnits <= agentLimit.MinorUnits)
        {
            fundingSource = SupportRefundFundingSource.VendorBalance;
            initialStatus = SupportRefundStatus.Approved;
            routingAction = SupportRefundAuditAction.AutoApproved;
            routingNote = $"Within agent limit ({agentLimit.MinorUnits} {agentLimit.Currency.Code}); auto-approved against vendor balance.";
            approvedBy = requestedBy;
            approvedByRole = normalizedRole;
            approvedAt = now;
        }
        else
        {
            fundingSource = SupportRefundFundingSource.VendorBalance;
            initialStatus = SupportRefundStatus.PendingSeniorApproval;
            routingAction = SupportRefundAuditAction.EscalatedToSeniorSupport;
            routingNote = $"Exceeds agent limit ({agentLimit.MinorUnits} {agentLimit.Currency.Code}); escalated for distinct senior support approval.";
        }

        SupportRefundRequest request = new(
            id,
            paymentIntentId,
            orderGroupId,
            subOrderId,
            buyerId,
            vendorId,
            refundAmount,
            agentLimit,
            fundingSource,
            initialStatus,
            normalizedReason,
            requestedBy,
            normalizedRole,
            approvedBy,
            approvedByRole,
            approvedAt,
            now);

        request._auditEntries.Add(SupportRefundAuditEntry.Create(
            id,
            SupportRefundAuditAction.Requested,
            requestedBy,
            normalizedRole,
            normalizedReason,
            refundAmount,
            fundingSource,
            timeProvider));

        request._auditEntries.Add(SupportRefundAuditEntry.Create(
            id,
            routingAction,
            requestedBy,
            normalizedRole,
            routingNote,
            refundAmount,
            fundingSource,
            timeProvider));

        return Result.Success(request);
    }

    public Result Approve(
        Guid approverId,
        string approverRole,
        string? note,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (approverId == Guid.Empty)
        {
            return DisputeErrors.InvalidActorId;
        }

        string normalizedRole = approverRole?.Trim() ?? string.Empty;
        if (normalizedRole.Length == 0 || normalizedRole.Length > MaxRoleLength)
        {
            return DisputeErrors.InvalidActorRole;
        }

        if (Status is not (SupportRefundStatus.PendingSeniorApproval or SupportRefundStatus.PendingFinanceApproval))
        {
            return DisputeErrors.SupportRefundNotPending;
        }

        if (approverId == RequestedBy)
        {
            return DisputeErrors.SelfApprovalForbidden;
        }

        if (!IsAuthorizedForCurrentStage(normalizedRole))
        {
            return DisputeErrors.InsufficientApprovalRole;
        }

        SupportRefundAuditAction auditAction = Status == SupportRefundStatus.PendingSeniorApproval
            ? SupportRefundAuditAction.ApprovedBySeniorSupport
            : SupportRefundAuditAction.ApprovedByFinance;

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = SupportRefundStatus.Approved;
        ApprovedBy = approverId;
        ApprovedByRole = normalizedRole;
        ApprovedAt = now;
        UpdatedAt = now;

        string normalizedNote = string.IsNullOrWhiteSpace(note)
            ? $"Approved by {normalizedRole}."
            : note.Trim();

        _auditEntries.Add(SupportRefundAuditEntry.Create(
            Id,
            auditAction,
            approverId,
            normalizedRole,
            normalizedNote,
            RefundAmount,
            FundingSource,
            timeProvider));

        return Result.Success();
    }

    public Result Reject(
        Guid reviewerId,
        string reviewerRole,
        string reason,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (reviewerId == Guid.Empty)
        {
            return DisputeErrors.InvalidActorId;
        }

        string normalizedRole = reviewerRole?.Trim() ?? string.Empty;
        if (normalizedRole.Length == 0 || normalizedRole.Length > MaxRoleLength)
        {
            return DisputeErrors.InvalidActorRole;
        }

        if (Status is not (SupportRefundStatus.PendingSeniorApproval or SupportRefundStatus.PendingFinanceApproval))
        {
            return DisputeErrors.SupportRefundNotPending;
        }

        if (!IsAuthorizedForCurrentStage(normalizedRole))
        {
            return DisputeErrors.InsufficientApprovalRole;
        }

        string normalizedReason = reason?.Trim() ?? string.Empty;
        if (normalizedReason.Length == 0 || normalizedReason.Length > MaxReasonLength)
        {
            return DisputeErrors.RejectionReasonRequired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = SupportRefundStatus.Rejected;
        RejectedBy = reviewerId;
        RejectionReason = normalizedReason;
        RejectedAt = now;
        UpdatedAt = now;

        _auditEntries.Add(SupportRefundAuditEntry.Create(
            Id,
            SupportRefundAuditAction.Rejected,
            reviewerId,
            normalizedRole,
            normalizedReason,
            RefundAmount,
            FundingSource,
            timeProvider));

        return Result.Success();
    }

    public Result MarkExecuted(
        JournalEntryId refundJournalEntryId,
        ProviderReference? refundProviderReference,
        Guid actorId,
        string actorRole,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(refundJournalEntryId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (actorId == Guid.Empty)
        {
            return DisputeErrors.InvalidActorId;
        }

        string normalizedRole = actorRole?.Trim() ?? string.Empty;
        if (normalizedRole.Length == 0 || normalizedRole.Length > MaxRoleLength)
        {
            return DisputeErrors.InvalidActorRole;
        }

        if (Status != SupportRefundStatus.Approved)
        {
            return DisputeErrors.SupportRefundNotApproved;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = SupportRefundStatus.Completed;
        RefundJournalEntryId = refundJournalEntryId;
        RefundProviderReference = refundProviderReference;
        UpdatedAt = now;

        string fundingLabel = FundingSource == SupportRefundFundingSource.PlatformGoodwillExpense
            ? "platform goodwill expense"
            : "vendor balance";

        _auditEntries.Add(SupportRefundAuditEntry.Create(
            Id,
            SupportRefundAuditAction.RefundExecuted,
            actorId,
            normalizedRole,
            $"Refund executed against {fundingLabel} (journal {refundJournalEntryId.Value:D}).",
            RefundAmount,
            FundingSource,
            timeProvider));

        return Result.Success();
    }

    private bool IsAuthorizedForCurrentStage(string role) =>
        Status switch
        {
            SupportRefundStatus.PendingSeniorApproval =>
                string.Equals(role, "SeniorSupport", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase),
            SupportRefundStatus.PendingFinanceApproval =>
                string.Equals(role, "Finance", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
}
