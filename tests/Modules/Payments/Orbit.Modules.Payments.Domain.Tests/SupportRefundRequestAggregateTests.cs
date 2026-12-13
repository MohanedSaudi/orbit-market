using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Domain.Tests;

public sealed class SupportRefundRequestAggregateTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private static Money Egp(long piastres) => Money.FromMinorUnits(piastres, Currency.Egp).Value;

    [Fact]
    public void Open_WhenOrderNotDelivered_ReturnsUseCancelFlowConflict()
    {
        FakeTimeProvider clock = new(BaseUtc);

        Result<SupportRefundRequest> result = SupportRefundRequest.Open(
            PaymentIntentId.New(clock),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(10_000),
            Egp(50_000),
            SupportRefundOrderEligibility.NotDelivered,
            "Buyer changed mind before delivery",
            Guid.CreateVersion7(),
            "Support",
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(DisputeErrors.UseCancelFlow, result.Error);
        Assert.Equal(ErrorType.Conflict, result.Error.Type);
    }

    [Fact]
    public void Open_WhenDeliveredWithinWindowAndWithinAgentLimit_AutoApprovesAgainstVendorBalanceAndAudits()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Guid agentId = Guid.CreateVersion7();

        Result<SupportRefundRequest> result = SupportRefundRequest.Open(
            PaymentIntentId.New(clock),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(25_000),
            Egp(50_000),
            SupportRefundOrderEligibility.DeliveredWindowOpen,
            "Item arrived missing accessory",
            agentId,
            "Support",
            clock);

        Assert.True(result.IsSuccess);
        SupportRefundRequest request = result.Value;
        Assert.Equal(SupportRefundStatus.Approved, request.Status);
        Assert.Equal(SupportRefundFundingSource.VendorBalance, request.FundingSource);
        Assert.Equal(agentId, request.ApprovedBy);
        Assert.Equal("Support", request.ApprovedByRole);
        Assert.Equal(2, request.AuditEntries.Count);
        Assert.Equal(SupportRefundAuditAction.Requested, request.AuditEntries[0].Action);
        Assert.Equal(SupportRefundAuditAction.AutoApproved, request.AuditEntries[1].Action);
    }

    [Fact]
    public void Open_WhenDeliveredWithinWindowAndOverAgentLimit_RequiresDistinctSeniorApprovalAndAudits()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Guid agentId = Guid.CreateVersion7();
        Guid seniorId = Guid.CreateVersion7();

        Result<SupportRefundRequest> opened = SupportRefundRequest.Open(
            PaymentIntentId.New(clock),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(75_000),
            Egp(50_000),
            SupportRefundOrderEligibility.DeliveredWindowOpen,
            "High-value defective electronics refund",
            agentId,
            "Support",
            clock);

        Assert.True(opened.IsSuccess);
        SupportRefundRequest request = opened.Value;
        Assert.Equal(SupportRefundStatus.PendingSeniorApproval, request.Status);
        Assert.Equal(SupportRefundFundingSource.VendorBalance, request.FundingSource);
        Assert.Equal(2, request.AuditEntries.Count);
        Assert.Equal(SupportRefundAuditAction.EscalatedToSeniorSupport, request.AuditEntries[1].Action);

        // Four-eyes: requester cannot self-approve even with elevated role.
        Result selfApprove = request.Approve(agentId, "SeniorSupport", "Self-approved", clock);
        Assert.True(selfApprove.IsFailure);
        Assert.Equal(DisputeErrors.SelfApprovalForbidden, selfApprove.Error);

        // Wrong role: regular Support or Finance cannot perform SeniorSupport step.
        Result wrongRole = request.Approve(seniorId, "Support", "Trying without senior role", clock);
        Assert.True(wrongRole.IsFailure);
        Assert.Equal(DisputeErrors.InsufficientApprovalRole, wrongRole.Error);

        clock.Advance(TimeSpan.FromMinutes(15));
        Result approved = request.Approve(seniorId, "SeniorSupport", "Verified defect photos", clock);
        Assert.True(approved.IsSuccess);
        Assert.Equal(SupportRefundStatus.Approved, request.Status);
        Assert.Equal(seniorId, request.ApprovedBy);
        Assert.Equal(3, request.AuditEntries.Count);
        Assert.Equal(SupportRefundAuditAction.ApprovedBySeniorSupport, request.AuditEntries[2].Action);
    }

    [Fact]
    public void Open_WhenWindowClosed_EscalatesToFinanceAsGoodwillExpenseEvenWhenBelowAgentLimit()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Guid agentId = Guid.CreateVersion7();
        Guid seniorId = Guid.CreateVersion7();
        Guid financeId = Guid.CreateVersion7();

        Result<SupportRefundRequest> opened = SupportRefundRequest.Open(
            PaymentIntentId.New(clock),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(15_000),
            Egp(50_000),
            SupportRefundOrderEligibility.WindowClosed,
            "Loyal buyer post-window goodwill gesture",
            agentId,
            "Support",
            clock);

        Assert.True(opened.IsSuccess);
        SupportRefundRequest request = opened.Value;
        Assert.Equal(SupportRefundStatus.PendingFinanceApproval, request.Status);
        Assert.Equal(SupportRefundFundingSource.PlatformGoodwillExpense, request.FundingSource);
        Assert.Equal(SupportRefundAuditAction.EscalatedToFinance, request.AuditEntries[1].Action);

        // SeniorSupport cannot approve Finance goodwill escalation.
        Result seniorAttempt = request.Approve(seniorId, "SeniorSupport", "Senior cannot approve goodwill", clock);
        Assert.True(seniorAttempt.IsFailure);
        Assert.Equal(DisputeErrors.InsufficientApprovalRole, seniorAttempt.Error);

        clock.Advance(TimeSpan.FromHours(1));
        Result financeApprove = request.Approve(financeId, "Finance", "Approved goodwill budget", clock);
        Assert.True(financeApprove.IsSuccess);
        Assert.Equal(SupportRefundStatus.Approved, request.Status);
        Assert.Equal(SupportRefundAuditAction.ApprovedByFinance, request.AuditEntries[2].Action);

        JournalEntryId journalId = JournalEntryId.New(clock);
        Result executed = request.MarkExecuted(
            journalId,
            ProviderReference.Create("Paymob", "ref-gw-01").Value,
            financeId,
            "Finance",
            clock);

        Assert.True(executed.IsSuccess);
        Assert.Equal(SupportRefundStatus.Completed, request.Status);
        Assert.Equal(journalId, request.RefundJournalEntryId);
        Assert.Equal(4, request.AuditEntries.Count);
        Assert.Equal(SupportRefundAuditAction.RefundExecuted, request.AuditEntries[3].Action);
    }

    [Fact]
    public void Reject_WhenPending_TransitionsToRejectedWithAuditAndBlocksFurtherAction()
    {
        FakeTimeProvider clock = new(BaseUtc);
        Guid agentId = Guid.CreateVersion7();
        Guid seniorId = Guid.CreateVersion7();

        SupportRefundRequest request = SupportRefundRequest.Open(
            PaymentIntentId.New(clock),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Egp(90_000),
            Egp(50_000),
            SupportRefundOrderEligibility.DeliveredWindowOpen,
            "Claimed damage",
            agentId,
            "Support",
            clock).Value;

        Result rejected = request.Reject(seniorId, "SeniorSupport", "Insufficient evidence of defect", clock);
        Assert.True(rejected.IsSuccess);
        Assert.Equal(SupportRefundStatus.Rejected, request.Status);
        Assert.Equal(SupportRefundAuditAction.Rejected, request.AuditEntries[2].Action);

        Result approveAfterReject = request.Approve(Guid.CreateVersion7(), "Admin", "Late approve", clock);
        Assert.True(approveAfterReject.IsFailure);
        Assert.Equal(DisputeErrors.SupportRefundNotPending, approveAfterReject.Error);
    }
}
