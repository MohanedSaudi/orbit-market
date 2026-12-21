using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Ledger.Events;

namespace Orbit.Modules.Payments.Domain.Ledger;

/// <summary>
/// Strictly immutable, append-only double-entry journal entry.
/// Guarantees total debits equal total credits in a single currency at construction time;
/// corrections are modeled exclusively via <see cref="CreateReversal"/>.
/// </summary>
internal sealed class JournalEntry : AggregateRoot<JournalEntryId>
{
    public const int MaxReferenceTypeLength = 64;
    public const int MaxReferenceIdLength = 128;
    public const int MaxIdempotencyKeyLength = 128;
    public const int MaxDescriptionLength = 500;

    private readonly List<JournalLine> _lines = [];

    private JournalEntry(
        JournalEntryId id,
        string referenceType,
        string referenceId,
        string idempotencyKey,
        string description,
        Currency currency,
        JournalEntryId? reversedEntryId,
        DateTimeOffset postedAt,
        List<JournalLine> lines)
        : base(id)
    {
        ReferenceType = referenceType;
        ReferenceId = referenceId;
        IdempotencyKey = idempotencyKey;
        Description = description;
        Currency = currency;
        ReversedEntryId = reversedEntryId;
        PostedAt = postedAt;
        _lines = lines;
    }

    private JournalEntry()
    {
        ReferenceType = string.Empty;
        ReferenceId = string.Empty;
        IdempotencyKey = string.Empty;
        Description = string.Empty;
        Currency = Currency.Egp;
    }

    public string ReferenceType { get; private set; }

    public string ReferenceId { get; private set; }

    public string IdempotencyKey { get; private set; }

    public string Description { get; private set; }

    public Currency Currency { get; private set; }

    public JournalEntryId? ReversedEntryId { get; private set; }

    public DateTimeOffset PostedAt { get; private set; }

    public IReadOnlyList<JournalLine> Lines => _lines.AsReadOnly();

    public Money TotalDebits => Money.FromMinorUnits(_lines.Sum(line => line.DebitMinorUnits), Currency).Value;

    public Money TotalCredits => Money.FromMinorUnits(_lines.Sum(line => line.CreditMinorUnits), Currency).Value;

    public static Result<JournalEntry> Post(
        string referenceType,
        string referenceId,
        string idempotencyKey,
        string description,
        IReadOnlyCollection<JournalLineInput> lines,
        TimeProvider timeProvider,
        JournalEntryId? reversedEntryId = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(timeProvider);

        string normalizedRefType = referenceType?.Trim() ?? string.Empty;
        string normalizedRefId = referenceId?.Trim() ?? string.Empty;
        if (normalizedRefType.Length == 0 || normalizedRefType.Length > MaxReferenceTypeLength
            || normalizedRefId.Length == 0 || normalizedRefId.Length > MaxReferenceIdLength)
        {
            return LedgerErrors.InvalidReference;
        }

        string normalizedKey = idempotencyKey?.Trim() ?? string.Empty;
        if (normalizedKey.Length == 0 || normalizedKey.Length > MaxIdempotencyKeyLength)
        {
            return LedgerErrors.InvalidIdempotencyKey;
        }

        string normalizedDescription = description?.Trim() ?? string.Empty;
        if (normalizedDescription.Length == 0 || normalizedDescription.Length > MaxDescriptionLength)
        {
            return LedgerErrors.InvalidDescription;
        }

        if (lines.Count < 2)
        {
            return LedgerErrors.InsufficientLines;
        }

        Currency? entryCurrency = null;
        Int128 totalDebits = 0;
        Int128 totalCredits = 0;

        JournalEntryId entryId = JournalEntryId.New(timeProvider);
        List<JournalLine> materializedLines = new(lines.Count);

        foreach (JournalLineInput input in lines)
        {
            ArgumentNullException.ThrowIfNull(input);
            ArgumentNullException.ThrowIfNull(input.LedgerAccountId);
            ArgumentNullException.ThrowIfNull(input.Amount);

            if (input.Amount.MinorUnits <= 0)
            {
                return LedgerErrors.InvalidLineAmount;
            }

            string? normalizedMemo = string.IsNullOrWhiteSpace(input.Memo) ? null : input.Memo.Trim();
            if (normalizedMemo is not null && normalizedMemo.Length > JournalLine.MaxMemoLength)
            {
                return LedgerErrors.InvalidLineMemo;
            }

            if (entryCurrency is null)
            {
                entryCurrency = input.Amount.Currency;
            }
            else if (entryCurrency != input.Amount.Currency)
            {
                return LedgerErrors.CurrencyMismatch;
            }

            if (input.Side == JournalLineSide.Debit)
            {
                totalDebits += input.Amount.MinorUnits;
            }
            else
            {
                totalCredits += input.Amount.MinorUnits;
            }

            materializedLines.Add(JournalLine.Create(
                JournalLineId.New(timeProvider),
                entryId,
                input.LedgerAccountId,
                input.Side,
                input.Amount,
                normalizedMemo));
        }

        if (totalDebits > long.MaxValue || totalCredits > long.MaxValue)
        {
            return LedgerErrors.AmountOverflow;
        }

        if (totalDebits <= 0 || totalDebits != totalCredits)
        {
            return LedgerErrors.UnbalancedEntry;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        JournalEntry entry = new(
            entryId,
            normalizedRefType,
            normalizedRefId,
            normalizedKey,
            normalizedDescription,
            entryCurrency!,
            reversedEntryId,
            now,
            materializedLines);

        Money totalAmount = Money.FromMinorUnits((long)totalDebits, entryCurrency!).Value;
        if (reversedEntryId is not null)
        {
            entry.RaiseDomainEvent(new LedgerReversalPostedDomainEvent(
                entry.Id,
                reversedEntryId,
                totalAmount,
                normalizedDescription,
                timeProvider));
        }
        else
        {
            entry.RaiseDomainEvent(new JournalEntryPostedDomainEvent(
                entry.Id,
                normalizedRefType,
                normalizedRefId,
                totalAmount,
                timeProvider));
        }

        return Result.Success(entry);
    }

    public Result<JournalEntry> CreateReversal(
        string idempotencyKey,
        string reason,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (ReversedEntryId is not null)
        {
            return LedgerErrors.CannotReverseReversal;
        }

        List<JournalLineInput> mirrorLines = new(_lines.Count);
        foreach (JournalLine line in _lines)
        {
            JournalLineInput mirrored = line.DebitMinorUnits > 0
                ? JournalLineInput.Credit(line.LedgerAccountId, line.Debit, line.Memo)
                : JournalLineInput.Debit(line.LedgerAccountId, line.Credit, line.Memo);
            mirrorLines.Add(mirrored);
        }

        return Post(
            referenceType: "Reversal",
            referenceId: Id.Value.ToString(),
            idempotencyKey: idempotencyKey,
            description: reason,
            lines: mirrorLines,
            timeProvider: timeProvider,
            reversedEntryId: Id);
    }

    public static Result<JournalEntry> PostCommissionCharge(
        Guid subOrderId,
        Guid vendorId,
        LedgerAccountId escrowAccountId,
        LedgerAccountId commissionRevenueAccountId,
        Money commissionAmount,
        string idempotencyKey,
        string description,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(escrowAccountId);
        ArgumentNullException.ThrowIfNull(commissionRevenueAccountId);
        ArgumentNullException.ThrowIfNull(commissionAmount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (subOrderId == Guid.Empty)
        {
            return LedgerErrors.InvalidReference;
        }

        if (vendorId == Guid.Empty)
        {
            return LedgerErrors.InvalidOwnerId;
        }

        Result<JournalEntry> entryResult = Post(
            referenceType: "CommissionCharge",
            referenceId: subOrderId.ToString("D"),
            idempotencyKey: idempotencyKey,
            description: description,
            lines:
            [
                JournalLineInput.Debit(escrowAccountId, commissionAmount, "Escrow debited for platform commission"),
                JournalLineInput.Credit(commissionRevenueAccountId, commissionAmount, "Platform commission revenue"),
            ],
            timeProvider: timeProvider);

        if (entryResult.IsFailure)
        {
            return entryResult.Error;
        }

        JournalEntry entry = entryResult.Value;
        entry.RaiseDomainEvent(new CommissionChargedDomainEvent(
            entry.Id,
            subOrderId,
            vendorId,
            commissionAmount,
            timeProvider));

        return Result.Success(entry);
    }

    public static Result<JournalEntry> PostEscrowRelease(
        Guid subOrderId,
        Guid vendorId,
        LedgerAccountId escrowAccountId,
        LedgerAccountId vendorPayableAccountId,
        Money releaseAmount,
        string idempotencyKey,
        string description,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(escrowAccountId);
        ArgumentNullException.ThrowIfNull(vendorPayableAccountId);
        ArgumentNullException.ThrowIfNull(releaseAmount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (subOrderId == Guid.Empty)
        {
            return LedgerErrors.InvalidReference;
        }

        if (vendorId == Guid.Empty)
        {
            return LedgerErrors.InvalidOwnerId;
        }

        Result<JournalEntry> entryResult = Post(
            referenceType: "EscrowRelease",
            referenceId: subOrderId.ToString("D"),
            idempotencyKey: idempotencyKey,
            description: description,
            lines:
            [
                JournalLineInput.Debit(escrowAccountId, releaseAmount, "Escrow released after return window"),
                JournalLineInput.Credit(vendorPayableAccountId, releaseAmount, "Vendor payable credited"),
            ],
            timeProvider: timeProvider);

        if (entryResult.IsFailure)
        {
            return entryResult.Error;
        }

        JournalEntry entry = entryResult.Value;
        entry.RaiseDomainEvent(new EscrowReleasedDomainEvent(
            entry.Id,
            subOrderId,
            vendorId,
            releaseAmount,
            timeProvider));
        entry.RaiseDomainEvent(new VendorBalanceCreditedDomainEvent(
            entry.Id,
            vendorId,
            releaseAmount,
            timeProvider));

        return Result.Success(entry);
    }

    public static Result<JournalEntry> PostAdTopUp(
        Guid topUpId,
        Guid storeId,
        Guid paymentIntentId,
        LedgerAccountId platformCashAccountId,
        LedgerAccountId adWalletLiabilityAccountId,
        Money amount,
        string idempotencyKey,
        string description,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(platformCashAccountId);
        ArgumentNullException.ThrowIfNull(adWalletLiabilityAccountId);
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (topUpId == Guid.Empty || paymentIntentId == Guid.Empty)
        {
            return LedgerErrors.InvalidReference;
        }

        if (storeId == Guid.Empty)
        {
            return LedgerErrors.InvalidOwnerId;
        }

        Result<JournalEntry> entryResult = Post(
            referenceType: "AdTopUp",
            referenceId: topUpId.ToString("D"),
            idempotencyKey: idempotencyKey,
            description: description,
            lines:
            [
                JournalLineInput.Debit(platformCashAccountId, amount, "Ad wallet top-up cash received"),
                JournalLineInput.Credit(adWalletLiabilityAccountId, amount, "Vendor ad wallet liability credited"),
            ],
            timeProvider: timeProvider);

        if (entryResult.IsFailure)
        {
            return entryResult.Error;
        }

        JournalEntry entry = entryResult.Value;
        entry.RaiseDomainEvent(new AdTopUpPaidDomainEvent(
            entry.Id,
            topUpId,
            storeId,
            amount,
            paymentIntentId,
            timeProvider));

        return Result.Success(entry);
    }

    public static Result<JournalEntry> PostAdRevenueRecognition(
        string referenceType,
        string referenceId,
        Guid storeId,
        LedgerAccountId adWalletLiabilityAccountId,
        LedgerAccountId adRevenueAccountId,
        Money amount,
        string idempotencyKey,
        string description,
        string debitMemo,
        string creditMemo,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(adWalletLiabilityAccountId);
        ArgumentNullException.ThrowIfNull(adRevenueAccountId);
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (storeId == Guid.Empty)
        {
            return LedgerErrors.InvalidOwnerId;
        }

        return Post(
            referenceType: referenceType,
            referenceId: referenceId,
            idempotencyKey: idempotencyKey,
            description: description,
            lines:
            [
                JournalLineInput.Debit(adWalletLiabilityAccountId, amount, debitMemo),
                JournalLineInput.Credit(adRevenueAccountId, amount, creditMemo),
            ],
            timeProvider: timeProvider);
    }
}
