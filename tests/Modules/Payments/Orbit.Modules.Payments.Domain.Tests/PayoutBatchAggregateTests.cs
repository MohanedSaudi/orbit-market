using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Domain.Payouts.Events;

namespace Orbit.Modules.Payments.Domain.Tests;

public sealed class PayoutBatchAggregateTests
{
    private const string ValidEgyptIban1 = "EG380019000500000000263180002";
    private const string ValidEgyptIban2 = "EG110019000500000000263180003";
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 14, 2, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Build_WithEligibleVendors_CreatesOneLinePerVendorTotalsAndRaisesBuiltEvent()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid vendor1 = Guid.CreateVersion7();
        Guid vendor2 = Guid.CreateVersion7();
        BankAccount bank1 = CreateEligibleBankAccount(vendor1, ValidEgyptIban1, Currency.Egp, clock);
        BankAccount bank2 = CreateEligibleBankAccount(vendor2, ValidEgyptIban2, Currency.Egp, clock);
        clock.Advance(TimeSpan.FromHours(72));

        PayoutCandidate[] candidates =
        [
            PayoutCandidate.From(vendor1, Money.FromMinorUnits(150_000, Currency.Egp).Value, bank1, payoutHold: null),
            PayoutCandidate.From(vendor2, Money.FromMinorUnits(250_500, Currency.Egp).Value, bank2, VendorPayoutHold.CreateReleased(vendor2, 2, clock)),
        ];

        Result<PayoutBatch> result = PayoutBatch.Build(
            "  payout-2026-12-17-egp  ",
            Currency.Egp,
            Money.FromMinorUnits(50_000, Currency.Egp).Value,
            candidates,
            clock);

        Assert.True(result.IsSuccess);
        PayoutBatch batch = result.Value;
        Assert.Equal("payout-2026-12-17-egp", batch.IdempotencyKey);
        Assert.Equal(Currency.Egp, batch.Currency);
        Assert.Equal(400_500, batch.TotalAmount.MinorUnits);
        Assert.Equal(PayoutBatchStatus.Built, batch.Status);
        Assert.Null(batch.BuiltBy);
        Assert.Equal(clock.GetUtcNow(), batch.BuiltAt);
        Assert.Empty(batch.SkippedVendors);
        Assert.Equal(2, batch.Lines.Count);

        PayoutLine line1 = Assert.Single(batch.Lines, l => l.VendorId == vendor1);
        Assert.Equal(batch.Id, line1.PayoutBatchId);
        Assert.Equal(bank1.Id, line1.BankAccountId);
        Assert.Equal(bank1.GetMaskedIban(), line1.MaskedIban);
        Assert.Equal(150_000, line1.Amount.MinorUnits);
        Assert.Equal($"payout-2026-12-17-egp:{vendor1:N}", line1.LineIdempotencyKey);
        Assert.Equal(PayoutLineStatus.Pending, line1.Status);

        PayoutBatchBuiltDomainEvent builtEvent = Assert.Single(
            batch.DomainEvents.OfType<PayoutBatchBuiltDomainEvent>());
        Assert.Equal(batch.Id, builtEvent.PayoutBatchId);
        Assert.Equal("payout-2026-12-17-egp", builtEvent.IdempotencyKey);
        Assert.Equal(400_500, builtEvent.TotalAmount.MinorUnits);
        Assert.Equal(2, builtEvent.LineCount);
        Assert.Equal(0, builtEvent.SkippedCount);
    }

    [Fact]
    public void Build_SkipsSuspendedVendorsCoolingOffAccountsMissingBankCurrencyMismatchAndBelowThreshold()
    {
        FakeTimeProvider clock = new(BaseNow);

        Guid eligibleVendor = Guid.CreateVersion7();
        Guid suspendedVendor = Guid.CreateVersion7();
        Guid coolingOffVendor = Guid.CreateVersion7();
        Guid missingBankVendor = Guid.CreateVersion7();
        Guid wrongCurrencyBankVendor = Guid.CreateVersion7();
        Guid belowThresholdVendor = Guid.CreateVersion7();
        Guid zeroBalanceVendor = Guid.CreateVersion7();

        BankAccount eligibleBank = CreateEligibleBankAccount(eligibleVendor, ValidEgyptIban1, Currency.Egp, clock);
        BankAccount suspendedBank = CreateEligibleBankAccount(suspendedVendor, ValidEgyptIban2, Currency.Egp, clock);
        BankAccount wrongCurrencyBank = CreateEligibleBankAccount(wrongCurrencyBankVendor, ValidEgyptIban1, Currency.Sar, clock);
        BankAccount belowThresholdBank = CreateEligibleBankAccount(belowThresholdVendor, ValidEgyptIban2, Currency.Egp, clock);
        BankAccount zeroBalanceBank = CreateEligibleBankAccount(zeroBalanceVendor, ValidEgyptIban1, Currency.Egp, clock);

        // Advance 72h so existing accounts clear cooling-off, then register cooling-off vendor 1s after.
        clock.Advance(TimeSpan.FromHours(72));
        BankAccount coolingOffBank = CreateEligibleBankAccount(coolingOffVendor, ValidEgyptIban2, Currency.Egp, clock);
        clock.Advance(TimeSpan.FromHours(72).Add(TimeSpan.FromSeconds(-1)));

        VendorPayoutHold activeHold = VendorPayoutHold.CreateHeld(suspendedVendor, "Compliance hold", 1, clock);

        PayoutCandidate[] candidates =
        [
            PayoutCandidate.From(eligibleVendor, Money.FromMinorUnits(100_000, Currency.Egp).Value, eligibleBank, null),
            PayoutCandidate.From(suspendedVendor, Money.FromMinorUnits(200_000, Currency.Egp).Value, suspendedBank, activeHold),
            PayoutCandidate.From(coolingOffVendor, Money.FromMinorUnits(300_000, Currency.Egp).Value, coolingOffBank, null),
            PayoutCandidate.From(missingBankVendor, Money.FromMinorUnits(150_000, Currency.Egp).Value, null, null),
            PayoutCandidate.From(wrongCurrencyBankVendor, Money.FromMinorUnits(150_000, Currency.Egp).Value, wrongCurrencyBank, null),
            PayoutCandidate.From(belowThresholdVendor, Money.FromMinorUnits(99_999, Currency.Egp).Value, belowThresholdBank, null),
            PayoutCandidate.From(zeroBalanceVendor, Money.Zero(Currency.Egp), zeroBalanceBank, null),
        ];

        Result<PayoutBatch> result = PayoutBatch.Build(
            "payout-mixed-skip",
            Currency.Egp,
            Money.FromMinorUnits(100_000, Currency.Egp).Value,
            candidates,
            clock);

        Assert.True(result.IsSuccess);
        PayoutBatch batch = result.Value;

        PayoutLine onlyLine = Assert.Single(batch.Lines);
        Assert.Equal(eligibleVendor, onlyLine.VendorId);
        Assert.Equal(100_000, batch.TotalAmount.MinorUnits);

        Assert.Equal(6, batch.SkippedVendors.Count);
        Assert.Contains(batch.SkippedVendors, s => s.VendorId == suspendedVendor && s.Reason == PayoutSkipReason.VendorSuspended);
        Assert.Contains(batch.SkippedVendors, s => s.VendorId == coolingOffVendor && s.Reason == PayoutSkipReason.BankAccountCoolingOff);
        Assert.Contains(batch.SkippedVendors, s => s.VendorId == missingBankVendor && s.Reason == PayoutSkipReason.MissingBankAccount);
        Assert.Contains(batch.SkippedVendors, s => s.VendorId == wrongCurrencyBankVendor && s.Reason == PayoutSkipReason.BankAccountCurrencyMismatch);
        Assert.Contains(batch.SkippedVendors, s => s.VendorId == belowThresholdVendor && s.Reason == PayoutSkipReason.BelowMinimumThreshold);
        Assert.Contains(batch.SkippedVendors, s => s.VendorId == zeroBalanceVendor && s.Reason == PayoutSkipReason.BelowMinimumThreshold);

        PayoutBatchBuiltDomainEvent builtEvent = Assert.Single(batch.DomainEvents.OfType<PayoutBatchBuiltDomainEvent>());
        Assert.Equal(1, builtEvent.LineCount);
        Assert.Equal(6, builtEvent.SkippedCount);

        // Advance 1 second: cooling-off vendor hits exact 72h boundary and becomes eligible.
        clock.Advance(TimeSpan.FromSeconds(1));
        Result<PayoutBatch> afterCoolingOff = PayoutBatch.Build(
            "payout-after-cooling-off",
            Currency.Egp,
            Money.FromMinorUnits(100_000, Currency.Egp).Value,
            [PayoutCandidate.From(coolingOffVendor, Money.FromMinorUnits(300_000, Currency.Egp).Value, coolingOffBank, null)],
            clock);

        Assert.True(afterCoolingOff.IsSuccess);
        Assert.Single(afterCoolingOff.Value.Lines, l => l.VendorId == coolingOffVendor);
    }

    [Fact]
    public void Build_WhenDuplicateVendorPresent_ReturnsDuplicateVendorInBatch()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid vendorId = Guid.CreateVersion7();
        BankAccount bank = CreateEligibleBankAccount(vendorId, ValidEgyptIban1, Currency.Egp, clock);
        clock.Advance(TimeSpan.FromHours(72));

        PayoutCandidate[] duplicates =
        [
            new(vendorId, Money.FromMinorUnits(100_000, Currency.Egp).Value, bank, IsSuspended: false),
            new(vendorId, Money.FromMinorUnits(50_000, Currency.Egp).Value, bank, IsSuspended: false),
        ];

        Result<PayoutBatch> result = PayoutBatch.Build(
            "payout-dup",
            Currency.Egp,
            Money.Zero(Currency.Egp),
            duplicates,
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(PayoutErrors.DuplicateVendorInBatch, result.Error);
    }

    [Fact]
    public void Build_WhenAllCandidatesSkippedOrInvalidInputs_ReturnsExpectedErrors()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid vendorId = Guid.CreateVersion7();
        Guid otherVendorId = Guid.CreateVersion7();
        BankAccount coolingOffBank = CreateEligibleBankAccount(vendorId, ValidEgyptIban1, Currency.Egp, clock);

        // Only cooling-off candidate -> NoEligibleVendors
        Result<PayoutBatch> noEligible = PayoutBatch.Build(
            "payout-empty",
            Currency.Egp,
            Money.Zero(Currency.Egp),
            [new PayoutCandidate(vendorId, Money.FromMinorUnits(100_000, Currency.Egp).Value, coolingOffBank, IsSuspended: false)],
            clock);
        Assert.Equal(PayoutErrors.NoEligibleVendors, noEligible.Error);

        // Empty candidates -> NoEligibleVendors
        Result<PayoutBatch> emptyList = PayoutBatch.Build(
            "payout-empty-2",
            Currency.Egp,
            Money.Zero(Currency.Egp),
            [],
            clock);
        Assert.Equal(PayoutErrors.NoEligibleVendors, emptyList.Error);

        // Blank idempotency key
        Assert.Equal(
            PayoutErrors.InvalidIdempotencyKey,
            PayoutBatch.Build("  ", Currency.Egp, Money.Zero(Currency.Egp), [], clock).Error);

        // Empty builtBy actor
        Assert.Equal(
            PayoutErrors.InvalidActorId,
            PayoutBatch.Build("key", Currency.Egp, Money.Zero(Currency.Egp), [], clock, builtBy: Guid.Empty).Error);

        // Threshold currency mismatch
        Assert.Equal(
            PayoutErrors.CurrencyMismatch,
            PayoutBatch.Build("key", Currency.Egp, Money.Zero(Currency.Sar), [], clock).Error);

        // Candidate empty vendor id
        Assert.Equal(
            PayoutErrors.InvalidVendorId,
            PayoutBatch.Build(
                "key",
                Currency.Egp,
                Money.Zero(Currency.Egp),
                [new PayoutCandidate(Guid.Empty, Money.FromMinorUnits(10_000, Currency.Egp).Value, null, false)],
                clock).Error);

        // Candidate balance currency mismatch
        Assert.Equal(
            PayoutErrors.CurrencyMismatch,
            PayoutBatch.Build(
                "key",
                Currency.Egp,
                Money.Zero(Currency.Egp),
                [new PayoutCandidate(vendorId, Money.FromMinorUnits(10_000, Currency.Sar).Value, coolingOffBank, false)],
                clock).Error);

        // Bank account belongs to different vendor
        Assert.Equal(
            PayoutErrors.BankAccountVendorMismatch,
            PayoutBatch.Build(
                "key",
                Currency.Egp,
                Money.Zero(Currency.Egp),
                [new PayoutCandidate(otherVendorId, Money.FromMinorUnits(10_000, Currency.Egp).Value, coolingOffBank, false)],
                clock).Error);
    }

    [Fact]
    public void Build_WhenTotalAmountOverflowsInt64_ReturnsAmountOverflow()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid vendor1 = Guid.CreateVersion7();
        Guid vendor2 = Guid.CreateVersion7();
        BankAccount bank1 = CreateEligibleBankAccount(vendor1, ValidEgyptIban1, Currency.Egp, clock);
        BankAccount bank2 = CreateEligibleBankAccount(vendor2, ValidEgyptIban2, Currency.Egp, clock);
        clock.Advance(TimeSpan.FromHours(72));

        PayoutCandidate[] candidates =
        [
            new(vendor1, Money.FromMinorUnits(long.MaxValue, Currency.Egp).Value, bank1, false),
            new(vendor2, Money.FromMinorUnits(1, Currency.Egp).Value, bank2, false),
        ];

        Result<PayoutBatch> result = PayoutBatch.Build(
            "payout-overflow",
            Currency.Egp,
            Money.Zero(Currency.Egp),
            candidates,
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(PayoutErrors.AmountOverflow, result.Error);
    }

    [Fact]
    public void Approve_WhenReviewerOrBuilderAttemptsToApproveOwnBatch_ReturnsFourEyesViolation()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid builderId = Guid.CreateVersion7();
        Guid reviewerId = Guid.CreateVersion7();
        Guid approverId = Guid.CreateVersion7();
        PayoutBatch batch = CreateSingleLineBatch(clock, builtBy: builderId);

        // Cannot approve before review
        Assert.Equal(PayoutErrors.BatchNotReviewed, batch.Approve(approverId, clock).Error);

        // Invalid reviewer id
        Assert.Equal(PayoutErrors.InvalidActorId, batch.Review(Guid.Empty, clock).Error);

        // Review succeeds
        Result review = batch.Review(reviewerId, clock);
        Assert.True(review.IsSuccess);
        Assert.Equal(PayoutBatchStatus.Reviewed, batch.Status);
        Assert.Equal(reviewerId, batch.ReviewedBy);

        // Cannot review twice
        Assert.Equal(PayoutErrors.InvalidStatusTransition, batch.Review(approverId, clock).Error);

        // Reviewer attempting to approve their own batch -> FourEyesViolation (Forbidden)
        Result selfApprove = batch.Approve(reviewerId, clock);
        Assert.True(selfApprove.IsFailure);
        Assert.Equal(PayoutErrors.FourEyesViolation, selfApprove.Error);
        Assert.Equal(ErrorType.Forbidden, selfApprove.Error.Type);

        // Manual builder attempting to approve their own batch -> FourEyesViolation
        Result builderApprove = batch.Approve(builderId, clock);
        Assert.True(builderApprove.IsFailure);
        Assert.Equal(PayoutErrors.FourEyesViolation, builderApprove.Error);

        // Distinct officer approves -> Approved + PayoutBatchApprovedDomainEvent
        clock.Advance(TimeSpan.FromMinutes(15));
        Result approve = batch.Approve(approverId, clock);
        Assert.True(approve.IsSuccess);
        Assert.Equal(PayoutBatchStatus.Approved, batch.Status);
        Assert.Equal(approverId, batch.ApprovedBy);
        Assert.Equal(clock.GetUtcNow(), batch.ApprovedAt);

        PayoutBatchApprovedDomainEvent approvedEvent = Assert.Single(
            batch.DomainEvents.OfType<PayoutBatchApprovedDomainEvent>());
        Assert.Equal(batch.Id, approvedEvent.PayoutBatchId);
        Assert.Equal(reviewerId, approvedEvent.ReviewedBy);
        Assert.Equal(approverId, approvedEvent.ApprovedBy);
        Assert.Equal(batch.TotalAmount, approvedEvent.TotalAmount);
        Assert.Equal(1, approvedEvent.LineCount);
    }

    [Fact]
    public void SendingAndLineOutcomes_TransitionToCompletedPartiallyFailedAndFailedWithEvents()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid reviewerId = Guid.CreateVersion7();
        Guid approverId = Guid.CreateVersion7();
        Guid vendor1 = Guid.CreateVersion7();
        Guid vendor2 = Guid.CreateVersion7();
        BankAccount bank1 = CreateEligibleBankAccount(vendor1, ValidEgyptIban1, Currency.Egp, clock);
        BankAccount bank2 = CreateEligibleBankAccount(vendor2, ValidEgyptIban2, Currency.Egp, clock);
        clock.Advance(TimeSpan.FromHours(72));

        PayoutBatch batch = PayoutBatch.Build(
            "payout-send-mix",
            Currency.Egp,
            Money.Zero(Currency.Egp),
            [
                new PayoutCandidate(vendor1, Money.FromMinorUnits(120_000, Currency.Egp).Value, bank1, false),
                new PayoutCandidate(vendor2, Money.FromMinorUnits(80_000, Currency.Egp).Value, bank2, false),
            ],
            clock).Value;

        // Cannot start sending before Approved
        Assert.Equal(PayoutErrors.InvalidStatusTransition, batch.BeginSending(clock).Error);

        Assert.True(batch.Review(reviewerId, clock).IsSuccess);
        Assert.True(batch.Approve(approverId, clock).IsSuccess);
        batch.ClearDomainEvents();

        // Cannot mark lines before BeginSending
        PayoutLine line1 = batch.Lines[0];
        PayoutLine line2 = batch.Lines[1];
        Assert.Equal(
            PayoutErrors.InvalidStatusTransition,
            batch.MarkLineSent(line1.Id, "TXN-1", null, clock).Error);

        Assert.True(batch.BeginSending(clock).IsSuccess);
        Assert.Equal(PayoutBatchStatus.Sending, batch.Status);

        // Validation guards
        Assert.Equal(PayoutErrors.PayoutLineNotFound, batch.MarkLineSent(PayoutLineId.New(clock), "TXN-X", null, clock).Error);
        Assert.Equal(PayoutErrors.InvalidBankTransferReference, batch.MarkLineSent(line1.Id, "  ", null, clock).Error);
        Assert.Equal(PayoutErrors.InvalidFailureReason, batch.MarkLineFailed(line2.Id, "", clock).Error);

        // Line 1 sent
        JournalEntryId journalId = JournalEntryId.New(clock);
        Assert.True(batch.MarkLineSent(line1.Id, "  BANK-REF-001  ", journalId, clock).IsSuccess);
        Assert.Equal(PayoutLineStatus.Sent, line1.Status);
        Assert.Equal("BANK-REF-001", line1.BankTransferReference);
        Assert.Equal(journalId, line1.LedgerJournalEntryId);
        Assert.Equal(PayoutBatchStatus.Sending, batch.Status);

        // Cannot finalize line twice
        Assert.Equal(PayoutErrors.PayoutLineAlreadyFinalized, batch.MarkLineSent(line1.Id, "BANK-REF-002", null, clock).Error);
        Assert.Equal(PayoutErrors.PayoutLineAlreadyFinalized, batch.MarkLineFailed(line1.Id, "Late failure", clock).Error);

        // Line 2 fails -> batch completes as PartiallyFailed
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.True(batch.MarkLineFailed(line2.Id, "  Account closed by bank  ", clock).IsSuccess);
        Assert.Equal(PayoutLineStatus.Failed, line2.Status);
        Assert.Equal("Account closed by bank", line2.FailureReason);
        Assert.Equal(PayoutBatchStatus.PartiallyFailed, batch.Status);
        Assert.Equal(clock.GetUtcNow(), batch.CompletedAt);

        PayoutSentDomainEvent sentEvent = Assert.Single(batch.DomainEvents.OfType<PayoutSentDomainEvent>());
        Assert.Equal(line1.Id, sentEvent.PayoutLineId);
        Assert.Equal(vendor1, sentEvent.VendorId);
        Assert.Equal("BANK-REF-001", sentEvent.BankTransferReference);

        PayoutFailedDomainEvent failedEvent = Assert.Single(batch.DomainEvents.OfType<PayoutFailedDomainEvent>());
        Assert.Equal(line2.Id, failedEvent.PayoutLineId);
        Assert.Equal(vendor2, failedEvent.VendorId);
        Assert.Equal("Account closed by bank", failedEvent.FailureReason);
    }

    [Fact]
    public void Sending_AllSentMovesToCompleted_AndAllFailedMovesToFailed()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid reviewer = Guid.CreateVersion7();
        Guid approver = Guid.CreateVersion7();

        PayoutBatch completedBatch = CreateSingleLineBatch(clock);
        Assert.True(completedBatch.Review(reviewer, clock).IsSuccess);
        Assert.True(completedBatch.Approve(approver, clock).IsSuccess);
        Assert.True(completedBatch.BeginSending(clock).IsSuccess);
        Assert.True(completedBatch.MarkLineSent(completedBatch.Lines[0].Id, "BANK-OK-1", null, clock).IsSuccess);
        Assert.Equal(PayoutBatchStatus.Completed, completedBatch.Status);

        PayoutBatch failedBatch = CreateSingleLineBatch(clock);
        Assert.True(failedBatch.Review(reviewer, clock).IsSuccess);
        Assert.True(failedBatch.Approve(approver, clock).IsSuccess);
        Assert.True(failedBatch.BeginSending(clock).IsSuccess);
        Assert.True(failedBatch.MarkLineFailed(failedBatch.Lines[0].Id, "IBAN rejected", clock).IsSuccess);
        Assert.Equal(PayoutBatchStatus.Failed, failedBatch.Status);
    }

    private static BankAccount CreateEligibleBankAccount(
        Guid vendorId,
        string iban,
        Currency currency,
        FakeTimeProvider clock) =>
        BankAccount.Register(
            vendorId,
            "Vendor Owner",
            "CIB",
            iban,
            "CIBEEGCX",
            currency,
            Guid.CreateVersion7(),
            TimeSpan.FromHours(72),
            clock).Value;

    private static PayoutBatch CreateSingleLineBatch(FakeTimeProvider clock, Guid? builtBy = null)
    {
        Guid vendorId = Guid.CreateVersion7();
        BankAccount bank = CreateEligibleBankAccount(vendorId, ValidEgyptIban1, Currency.Egp, clock);
        clock.Advance(TimeSpan.FromHours(72));

        return PayoutBatch.Build(
            $"payout-{Guid.CreateVersion7():N}",
            Currency.Egp,
            Money.Zero(Currency.Egp),
            [new PayoutCandidate(vendorId, Money.FromMinorUnits(100_000, Currency.Egp).Value, bank, false)],
            clock,
            builtBy).Value;
    }
}
