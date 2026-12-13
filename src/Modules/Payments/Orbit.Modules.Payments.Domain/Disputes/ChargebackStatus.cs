namespace Orbit.Modules.Payments.Domain.Disputes;

internal enum ChargebackStatus
{
    Open = 0,
    EvidenceSubmitted = 1,
    Won = 2,
    Lost = 3,
}

internal enum SupportRefundStatus
{
    PendingSeniorApproval = 0,
    PendingFinanceApproval = 1,
    Approved = 2,
    Completed = 3,
    Rejected = 4,
}

internal enum SupportRefundFundingSource
{
    VendorBalance = 0,
    PlatformGoodwillExpense = 1,
}

internal enum SupportRefundOrderEligibility
{
    NotDelivered = 0,
    DeliveredWindowOpen = 1,
    WindowClosed = 2,
    Ineligible = 3,
}

internal enum SupportRefundAuditAction
{
    Requested = 0,
    AutoApproved = 1,
    EscalatedToSeniorSupport = 2,
    EscalatedToFinance = 3,
    ApprovedBySeniorSupport = 4,
    ApprovedByFinance = 5,
    Rejected = 6,
    RefundExecuted = 7,
}
