using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Disputes.Events;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Domain.Disputes;

internal sealed class Chargeback : AggregateRoot<ChargebackId>
{
    public const int MaxReasonCodeLength = 100;
    public const int MaxReasonLength = 500;

    private readonly List<Evidence> _evidences = [];

    private Chargeback(
        ChargebackId id,
        PaymentIntentId paymentIntentId,
        Guid orderGroupId,
        Guid subOrderId,
        Guid vendorId,
        ProviderReference providerDisputeReference,
        Money disputedAmount,
        string reasonCode,
        string reason,
        DateTimeOffset? evidenceDueAt,
        DateTimeOffset openedAt)
        : base(id)
    {
        PaymentIntentId = paymentIntentId;
        OrderGroupId = orderGroupId;
        SubOrderId = subOrderId;
        VendorId = vendorId;
        ProviderDisputeReference = providerDisputeReference;
        DisputedAmount = disputedAmount;
        ReasonCode = reasonCode;
        Reason = reason;
        Status = ChargebackStatus.Open;
        EvidenceDueAt = evidenceDueAt;
        OpenedAt = openedAt;
        UpdatedAt = openedAt;
    }

    private Chargeback()
    {
        PaymentIntentId = PaymentIntentId.From(Guid.Empty);
        ProviderDisputeReference = ProviderReference.Create("unknown", "unknown").Value;
        DisputedAmount = Money.Zero(Currency.Egp);
        ReasonCode = string.Empty;
        Reason = string.Empty;
    }

    public PaymentIntentId PaymentIntentId { get; private set; }

    public Guid OrderGroupId { get; private set; }

    public Guid SubOrderId { get; private set; }

    public Guid VendorId { get; private set; }

    public ProviderReference ProviderDisputeReference { get; private set; }

    public Money DisputedAmount { get; private set; }

    public string ReasonCode { get; private set; }

    public string Reason { get; private set; }

    public ChargebackStatus Status { get; private set; }

    public JournalEntryId? HoldJournalEntryId { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public DateTimeOffset? EvidenceDueAt { get; private set; }

    public DateTimeOffset? EvidenceSubmittedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<Evidence> Evidences => _evidences.AsReadOnly();

    public static Result<Chargeback> Open(
        PaymentIntentId paymentIntentId,
        Guid orderGroupId,
        Guid subOrderId,
        Guid vendorId,
        ProviderReference providerDisputeReference,
        Money disputedAmount,
        string reasonCode,
        string reason,
        DateTimeOffset? evidenceDueAt,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(paymentIntentId);
        ArgumentNullException.ThrowIfNull(providerDisputeReference);
        ArgumentNullException.ThrowIfNull(disputedAmount);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (orderGroupId == Guid.Empty)
        {
            return DisputeErrors.InvalidOrderGroupId;
        }

        if (subOrderId == Guid.Empty)
        {
            return DisputeErrors.InvalidSubOrderId;
        }

        if (vendorId == Guid.Empty)
        {
            return DisputeErrors.InvalidVendorId;
        }

        if (disputedAmount.MinorUnits <= 0)
        {
            return DisputeErrors.InvalidDisputedAmount;
        }

        string normalizedReasonCode = reasonCode?.Trim() ?? string.Empty;
        if (normalizedReasonCode.Length == 0 || normalizedReasonCode.Length > MaxReasonCodeLength)
        {
            return DisputeErrors.ReasonCodeRequired;
        }

        string normalizedReason = reason?.Trim() ?? string.Empty;
        if (normalizedReason.Length == 0 || normalizedReason.Length > MaxReasonLength)
        {
            return DisputeErrors.ReasonRequired;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (evidenceDueAt.HasValue && evidenceDueAt.Value < now)
        {
            return DisputeErrors.InvalidEvidenceDueDate;
        }

        Chargeback chargeback = new(
            ChargebackId.New(timeProvider),
            paymentIntentId,
            orderGroupId,
            subOrderId,
            vendorId,
            providerDisputeReference,
            disputedAmount,
            normalizedReasonCode,
            normalizedReason,
            evidenceDueAt?.ToUniversalTime(),
            now);

        chargeback.RaiseDomainEvent(new ChargebackOpenedDomainEvent(
            chargeback.Id,
            chargeback.PaymentIntentId,
            chargeback.OrderGroupId,
            chargeback.SubOrderId,
            chargeback.VendorId,
            chargeback.DisputedAmount,
            chargeback.ProviderDisputeReference,
            chargeback.ReasonCode,
            chargeback.Reason,
            timeProvider));

        return Result.Success(chargeback);
    }

    public Result<Evidence> SubmitEvidence(
        string evidenceType,
        string summary,
        string? documentUri,
        Guid submittedBy,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (Status is ChargebackStatus.Won or ChargebackStatus.Lost)
        {
            return DisputeErrors.ChargebackClosed;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (EvidenceDueAt.HasValue && now > EvidenceDueAt.Value)
        {
            return DisputeErrors.EvidenceDeadlinePassed;
        }

        Result<Evidence> evidenceResult = Evidence.Create(
            Id,
            evidenceType,
            summary,
            documentUri,
            submittedBy,
            timeProvider);
        if (evidenceResult.IsFailure)
        {
            return evidenceResult.Error;
        }

        _evidences.Add(evidenceResult.Value);
        Status = ChargebackStatus.EvidenceSubmitted;
        EvidenceSubmittedAt ??= now;
        UpdatedAt = now;

        return evidenceResult;
    }

    public Result AttachHoldJournalEntry(JournalEntryId journalEntryId)
    {
        ArgumentNullException.ThrowIfNull(journalEntryId);

        if (HoldJournalEntryId is not null)
        {
            return HoldJournalEntryId == journalEntryId
                ? Result.Success()
                : DisputeErrors.HoldJournalEntryAlreadyAttached;
        }

        HoldJournalEntryId = journalEntryId;
        return Result.Success();
    }
}
