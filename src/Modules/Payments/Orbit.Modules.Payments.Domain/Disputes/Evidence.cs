using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Disputes;

internal sealed class Evidence : Entity<EvidenceId>
{
    public const int MaxEvidenceTypeLength = 64;
    public const int MaxSummaryLength = 2000;
    public const int MaxDocumentUriLength = 1024;

    private Evidence(
        EvidenceId id,
        ChargebackId chargebackId,
        string evidenceType,
        string summary,
        string? documentUri,
        Guid submittedBy,
        DateTimeOffset submittedAt)
        : base(id)
    {
        ChargebackId = chargebackId;
        EvidenceType = evidenceType;
        Summary = summary;
        DocumentUri = documentUri;
        SubmittedBy = submittedBy;
        SubmittedAt = submittedAt;
    }

    private Evidence()
    {
        ChargebackId = ChargebackId.From(Guid.Empty);
        EvidenceType = string.Empty;
        Summary = string.Empty;
    }

    public ChargebackId ChargebackId { get; private set; }

    public string EvidenceType { get; private set; }

    public string Summary { get; private set; }

    public string? DocumentUri { get; private set; }

    public Guid SubmittedBy { get; private set; }

    public DateTimeOffset SubmittedAt { get; private set; }

    internal static Result<Evidence> Create(
        ChargebackId chargebackId,
        string evidenceType,
        string summary,
        string? documentUri,
        Guid submittedBy,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(chargebackId);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (submittedBy == Guid.Empty)
        {
            return DisputeErrors.InvalidActorId;
        }

        string normalizedType = evidenceType?.Trim() ?? string.Empty;
        if (normalizedType.Length == 0 || normalizedType.Length > MaxEvidenceTypeLength)
        {
            return DisputeErrors.InvalidEvidenceType;
        }

        string normalizedSummary = summary?.Trim() ?? string.Empty;
        if (normalizedSummary.Length == 0 || normalizedSummary.Length > MaxSummaryLength)
        {
            return DisputeErrors.InvalidEvidenceSummary;
        }

        string? normalizedUri = string.IsNullOrWhiteSpace(documentUri) ? null : documentUri.Trim();
        if (normalizedUri is not null && normalizedUri.Length > MaxDocumentUriLength)
        {
            return DisputeErrors.InvalidDocumentUri;
        }

        return Result.Success(new Evidence(
            EvidenceId.New(timeProvider),
            chargebackId,
            normalizedType,
            normalizedSummary,
            normalizedUri,
            submittedBy,
            timeProvider.GetUtcNow()));
    }
}
