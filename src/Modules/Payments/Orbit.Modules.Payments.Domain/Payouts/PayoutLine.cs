using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Domain.Payouts;

internal sealed class PayoutLine : Entity<PayoutLineId>
{
    public const int MaxLineIdempotencyKeyLength = 192;
    public const int MaxBankTransferReferenceLength = 128;
    public const int MaxFailureReasonLength = 500;
    public const int MaxMaskedIbanLength = 32;

    private PayoutLine(
        PayoutLineId id,
        PayoutBatchId payoutBatchId,
        Guid vendorId,
        BankAccountId bankAccountId,
        string maskedIban,
        Money amount,
        string lineIdempotencyKey)
        : base(id)
    {
        PayoutBatchId = payoutBatchId;
        VendorId = vendorId;
        BankAccountId = bankAccountId;
        MaskedIban = maskedIban;
        Amount = amount;
        LineIdempotencyKey = lineIdempotencyKey;
        Status = PayoutLineStatus.Pending;
    }

    private PayoutLine()
    {
        PayoutBatchId = PayoutBatchId.From(Guid.Empty);
        BankAccountId = BankAccountId.From(Guid.Empty);
        MaskedIban = string.Empty;
        Amount = Money.Zero(Currency.Egp);
        LineIdempotencyKey = string.Empty;
    }

    public PayoutBatchId PayoutBatchId { get; private set; }

    public Guid VendorId { get; private set; }

    public BankAccountId BankAccountId { get; private set; }

    public string MaskedIban { get; private set; }

    public Money Amount { get; private set; }

    public string LineIdempotencyKey { get; private set; }

    public PayoutLineStatus Status { get; private set; }

    public string? BankTransferReference { get; private set; }

    public JournalEntryId? LedgerJournalEntryId { get; private set; }

    public string? FailureReason { get; private set; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    internal static PayoutLine Create(
        PayoutLineId id,
        PayoutBatchId payoutBatchId,
        Guid vendorId,
        BankAccountId bankAccountId,
        string maskedIban,
        Money amount,
        string lineIdempotencyKey) =>
        new(id, payoutBatchId, vendorId, bankAccountId, maskedIban, amount, lineIdempotencyKey);

    internal Result MarkSent(
        string bankTransferReference,
        JournalEntryId? ledgerJournalEntryId,
        DateTimeOffset processedAt)
    {
        if (Status != PayoutLineStatus.Pending)
        {
            return PayoutErrors.PayoutLineAlreadyFinalized;
        }

        string normalizedReference = bankTransferReference?.Trim() ?? string.Empty;
        if (normalizedReference.Length == 0 || normalizedReference.Length > MaxBankTransferReferenceLength)
        {
            return PayoutErrors.InvalidBankTransferReference;
        }

        Status = PayoutLineStatus.Sent;
        BankTransferReference = normalizedReference;
        LedgerJournalEntryId = ledgerJournalEntryId;
        FailureReason = null;
        ProcessedAt = processedAt;
        return Result.Success();
    }

    internal Result MarkFailed(string failureReason, DateTimeOffset processedAt)
    {
        if (Status != PayoutLineStatus.Pending)
        {
            return PayoutErrors.PayoutLineAlreadyFinalized;
        }

        string normalizedReason = failureReason?.Trim() ?? string.Empty;
        if (normalizedReason.Length == 0 || normalizedReason.Length > MaxFailureReasonLength)
        {
            return PayoutErrors.InvalidFailureReason;
        }

        Status = PayoutLineStatus.Failed;
        FailureReason = normalizedReason;
        ProcessedAt = processedAt;
        return Result.Success();
    }
}
