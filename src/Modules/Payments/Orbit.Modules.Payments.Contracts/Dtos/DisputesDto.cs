namespace Orbit.Modules.Payments.Contracts.Dtos;

public sealed record ChargebackEvidenceDto(
    Guid EvidenceId,
    string EvidenceType,
    string Summary,
    string? DocumentUri,
    Guid SubmittedBy,
    DateTimeOffset SubmittedAt);

public sealed record ChargebackDto(
    Guid ChargebackId,
    Guid PaymentIntentId,
    Guid OrderGroupId,
    Guid SubOrderId,
    Guid VendorId,
    string ProviderName,
    string ProviderDisputeId,
    long DisputedAmountMinorUnits,
    string CurrencyCode,
    string ReasonCode,
    string Reason,
    string Status,
    Guid? HoldJournalEntryId,
    DateTimeOffset OpenedAt,
    DateTimeOffset? EvidenceDueAt,
    DateTimeOffset? EvidenceSubmittedAt,
    IReadOnlyList<ChargebackEvidenceDto> Evidences);

public sealed record SupportRefundAuditEntryDto(
    Guid AuditEntryId,
    string Action,
    Guid ActorId,
    string ActorRole,
    string Note,
    long AmountMinorUnits,
    string CurrencyCode,
    string FundingSource,
    DateTimeOffset OccurredAt);

public sealed record SupportRefundRequestDto(
    Guid SupportRefundRequestId,
    Guid PaymentIntentId,
    Guid OrderGroupId,
    Guid SubOrderId,
    Guid BuyerId,
    Guid VendorId,
    long RefundAmountMinorUnits,
    long AgentLimitMinorUnits,
    string CurrencyCode,
    string FundingSource,
    string Status,
    string Reason,
    Guid RequestedBy,
    string RequestedByRole,
    Guid? ApprovedBy,
    string? ApprovedByRole,
    DateTimeOffset? ApprovedAt,
    Guid? RejectedBy,
    string? RejectionReason,
    DateTimeOffset? RejectedAt,
    Guid? RefundJournalEntryId,
    DateTimeOffset CreatedAt,
    IReadOnlyList<SupportRefundAuditEntryDto> AuditEntries);
