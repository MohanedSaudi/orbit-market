using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Disputes;

internal sealed class SupportRefundAuditEntry : Entity<SupportRefundAuditEntryId>
{
    public const int MaxRoleLength = 64;
    public const int MaxNoteLength = 1000;

    private SupportRefundAuditEntry(
        SupportRefundAuditEntryId id,
        SupportRefundRequestId supportRefundRequestId,
        SupportRefundAuditAction action,
        Guid actorId,
        string actorRole,
        string note,
        Money amount,
        SupportRefundFundingSource fundingSource,
        DateTimeOffset occurredAt)
        : base(id)
    {
        SupportRefundRequestId = supportRefundRequestId;
        Action = action;
        ActorId = actorId;
        ActorRole = actorRole;
        Note = note;
        Amount = amount;
        FundingSource = fundingSource;
        OccurredAt = occurredAt;
    }

    private SupportRefundAuditEntry()
    {
        SupportRefundRequestId = SupportRefundRequestId.From(Guid.Empty);
        ActorRole = string.Empty;
        Note = string.Empty;
        Amount = Money.Zero(Currency.Egp);
    }

    public SupportRefundRequestId SupportRefundRequestId { get; private set; }

    public SupportRefundAuditAction Action { get; private set; }

    public Guid ActorId { get; private set; }

    public string ActorRole { get; private set; }

    public string Note { get; private set; }

    public Money Amount { get; private set; }

    public SupportRefundFundingSource FundingSource { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    internal static SupportRefundAuditEntry Create(
        SupportRefundRequestId supportRefundRequestId,
        SupportRefundAuditAction action,
        Guid actorId,
        string actorRole,
        string note,
        Money amount,
        SupportRefundFundingSource fundingSource,
        TimeProvider timeProvider)
    {
        string normalizedNote = note.Trim();
        if (normalizedNote.Length > MaxNoteLength)
        {
            normalizedNote = normalizedNote[..MaxNoteLength];
        }

        return new SupportRefundAuditEntry(
            SupportRefundAuditEntryId.New(timeProvider),
            supportRefundRequestId,
            action,
            actorId,
            actorRole.Trim(),
            normalizedNote,
            amount,
            fundingSource,
            timeProvider.GetUtcNow());
    }
}
