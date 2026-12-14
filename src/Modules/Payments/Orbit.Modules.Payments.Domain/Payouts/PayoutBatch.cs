using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Payouts.Events;

namespace Orbit.Modules.Payments.Domain.Payouts;

/// <summary>
/// Four-eyes vendor payout batch aggregate (<c>US-PAY-04</c>, <c>02-order-flows.md Fig 8</c>).
/// Guarantees one payout line per vendor per batch, skips suspended vendors and bank accounts
/// inside cooling-off, and enforces distinct reviewer/builder vs approver control.
/// </summary>
internal sealed class PayoutBatch : AggregateRoot<PayoutBatchId>
{
    public const int MaxIdempotencyKeyLength = 128;

    private readonly List<PayoutLine> _lines = [];
    private readonly List<SkippedPayoutVendor> _skippedVendors = [];

    private PayoutBatch(
        PayoutBatchId id,
        string idempotencyKey,
        Currency currency,
        Money totalAmount,
        Guid? builtBy,
        DateTimeOffset builtAt,
        List<PayoutLine> lines,
        List<SkippedPayoutVendor> skippedVendors)
        : base(id)
    {
        IdempotencyKey = idempotencyKey;
        Currency = currency;
        TotalAmount = totalAmount;
        Status = PayoutBatchStatus.Built;
        BuiltBy = builtBy;
        BuiltAt = builtAt;
        UpdatedAt = builtAt;
        _lines = lines;
        _skippedVendors = skippedVendors;
    }

    private PayoutBatch()
    {
        IdempotencyKey = string.Empty;
        Currency = Currency.Egp;
        TotalAmount = Money.Zero(Currency.Egp);
    }

    public string IdempotencyKey { get; private set; }

    public Currency Currency { get; private set; }

    public Money TotalAmount { get; private set; }

    public PayoutBatchStatus Status { get; private set; }

    public Guid? BuiltBy { get; private set; }

    public DateTimeOffset BuiltAt { get; private set; }

    public Guid? ReviewedBy { get; private set; }

    public DateTimeOffset? ReviewedAt { get; private set; }

    public Guid? ApprovedBy { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public DateTimeOffset? SendingStartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<PayoutLine> Lines => _lines.AsReadOnly();

    public IReadOnlyList<SkippedPayoutVendor> SkippedVendors => _skippedVendors.AsReadOnly();

    public static Result<PayoutBatch> Build(
        string idempotencyKey,
        Currency currency,
        Money minimumThreshold,
        IReadOnlyCollection<PayoutCandidate> candidates,
        TimeProvider timeProvider,
        Guid? builtBy = null)
    {
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(minimumThreshold);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(timeProvider);

        string normalizedKey = idempotencyKey?.Trim() ?? string.Empty;
        if (normalizedKey.Length == 0 || normalizedKey.Length > MaxIdempotencyKeyLength)
        {
            return PayoutErrors.InvalidIdempotencyKey;
        }

        if (builtBy.HasValue && builtBy.Value == Guid.Empty)
        {
            return PayoutErrors.InvalidActorId;
        }

        if (minimumThreshold.Currency != currency)
        {
            return PayoutErrors.CurrencyMismatch;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        PayoutBatchId batchId = PayoutBatchId.New(timeProvider);
        HashSet<Guid> seenVendors = [];
        List<PayoutLine> lines = [];
        List<SkippedPayoutVendor> skippedVendors = [];
        Int128 totalMinorUnits = 0;

        foreach (PayoutCandidate candidate in candidates)
        {
            ArgumentNullException.ThrowIfNull(candidate);
            ArgumentNullException.ThrowIfNull(candidate.AvailableBalance);

            if (candidate.VendorId == Guid.Empty)
            {
                return PayoutErrors.InvalidVendorId;
            }

            if (!seenVendors.Add(candidate.VendorId))
            {
                return PayoutErrors.DuplicateVendorInBatch;
            }

            if (candidate.AvailableBalance.Currency != currency)
            {
                return PayoutErrors.CurrencyMismatch;
            }

            if (candidate.BankAccount is not null && candidate.BankAccount.VendorId != candidate.VendorId)
            {
                return PayoutErrors.BankAccountVendorMismatch;
            }

            PayoutSkipReason? skipReason = EvaluateSkipReason(candidate, currency, minimumThreshold, now);
            if (skipReason.HasValue)
            {
                skippedVendors.Add(new SkippedPayoutVendor(
                    candidate.VendorId,
                    candidate.AvailableBalance,
                    skipReason.Value));
                continue;
            }

            totalMinorUnits += candidate.AvailableBalance.MinorUnits;
            lines.Add(PayoutLine.Create(
                PayoutLineId.New(timeProvider),
                batchId,
                candidate.VendorId,
                candidate.BankAccount!.Id,
                candidate.BankAccount.GetMaskedIban(),
                candidate.AvailableBalance,
                $"{normalizedKey}:{candidate.VendorId:N}"));
        }

        if (lines.Count == 0)
        {
            return PayoutErrors.NoEligibleVendors;
        }

        if (totalMinorUnits > long.MaxValue)
        {
            return PayoutErrors.AmountOverflow;
        }

        Money totalAmount = Money.FromMinorUnits((long)totalMinorUnits, currency).Value;
        PayoutBatch batch = new(
            batchId,
            normalizedKey,
            currency,
            totalAmount,
            builtBy,
            now,
            lines,
            skippedVendors);

        batch.RaiseDomainEvent(new PayoutBatchBuiltDomainEvent(
            batch.Id,
            batch.IdempotencyKey,
            batch.TotalAmount,
            batch.Lines.Count,
            batch.SkippedVendors.Count,
            timeProvider));

        return Result.Success(batch);
    }

    public Result Review(Guid reviewerId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (reviewerId == Guid.Empty)
        {
            return PayoutErrors.InvalidActorId;
        }

        if (Status != PayoutBatchStatus.Built)
        {
            return PayoutErrors.InvalidStatusTransition;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = PayoutBatchStatus.Reviewed;
        ReviewedBy = reviewerId;
        ReviewedAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Approve(Guid approverId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (approverId == Guid.Empty)
        {
            return PayoutErrors.InvalidActorId;
        }

        if (Status == PayoutBatchStatus.Built)
        {
            return PayoutErrors.BatchNotReviewed;
        }

        if (Status != PayoutBatchStatus.Reviewed)
        {
            return PayoutErrors.InvalidStatusTransition;
        }

        if (approverId == ReviewedBy || (BuiltBy.HasValue && approverId == BuiltBy.Value))
        {
            return PayoutErrors.FourEyesViolation;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = PayoutBatchStatus.Approved;
        ApprovedBy = approverId;
        ApprovedAt = now;
        UpdatedAt = now;

        RaiseDomainEvent(new PayoutBatchApprovedDomainEvent(
            Id,
            IdempotencyKey,
            ReviewedBy!.Value,
            approverId,
            TotalAmount,
            _lines.Count,
            timeProvider));

        return Result.Success();
    }

    public Result BeginSending(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != PayoutBatchStatus.Approved)
        {
            return PayoutErrors.InvalidStatusTransition;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Status = PayoutBatchStatus.Sending;
        SendingStartedAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result MarkLineSent(
        PayoutLineId lineId,
        string bankTransferReference,
        JournalEntryId? ledgerJournalEntryId,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(lineId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != PayoutBatchStatus.Sending)
        {
            return PayoutErrors.InvalidStatusTransition;
        }

        PayoutLine? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return PayoutErrors.PayoutLineNotFound;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result result = line.MarkSent(bankTransferReference, ledgerJournalEntryId, now);
        if (result.IsFailure)
        {
            return result.Error;
        }

        RaiseDomainEvent(new PayoutSentDomainEvent(
            Id,
            line.Id,
            line.VendorId,
            line.BankAccountId,
            line.Amount,
            line.BankTransferReference!,
            timeProvider));

        RefreshTerminalStatus(now);
        return Result.Success();
    }

    public Result MarkLineFailed(PayoutLineId lineId, string failureReason, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(lineId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status != PayoutBatchStatus.Sending)
        {
            return PayoutErrors.InvalidStatusTransition;
        }

        PayoutLine? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return PayoutErrors.PayoutLineNotFound;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result result = line.MarkFailed(failureReason, now);
        if (result.IsFailure)
        {
            return result.Error;
        }

        RaiseDomainEvent(new PayoutFailedDomainEvent(
            Id,
            line.Id,
            line.VendorId,
            line.BankAccountId,
            line.Amount,
            line.FailureReason!,
            timeProvider));

        RefreshTerminalStatus(now);
        return Result.Success();
    }

    private void RefreshTerminalStatus(DateTimeOffset now)
    {
        UpdatedAt = now;
        if (_lines.Any(l => l.Status == PayoutLineStatus.Pending))
        {
            return;
        }

        bool anySent = _lines.Any(l => l.Status == PayoutLineStatus.Sent);
        bool anyFailed = _lines.Any(l => l.Status == PayoutLineStatus.Failed);

        Status = (anySent, anyFailed) switch
        {
            (true, false) => PayoutBatchStatus.Completed,
            (false, true) => PayoutBatchStatus.Failed,
            _ => PayoutBatchStatus.PartiallyFailed,
        };
        CompletedAt = now;
    }

    private static PayoutSkipReason? EvaluateSkipReason(
        PayoutCandidate candidate,
        Currency batchCurrency,
        Money minimumThreshold,
        DateTimeOffset now)
    {
        if (candidate.IsSuspended)
        {
            return PayoutSkipReason.VendorSuspended;
        }

        if (candidate.BankAccount is null)
        {
            return PayoutSkipReason.MissingBankAccount;
        }

        if (candidate.BankAccount.Currency != batchCurrency)
        {
            return PayoutSkipReason.BankAccountCurrencyMismatch;
        }

        if (candidate.BankAccount.IsInCoolingOff(now))
        {
            return PayoutSkipReason.BankAccountCoolingOff;
        }

        if (candidate.AvailableBalance.MinorUnits <= 0
            || candidate.AvailableBalance.MinorUnits < minimumThreshold.MinorUnits)
        {
            return PayoutSkipReason.BelowMinimumThreshold;
        }

        return null;
    }
}
