using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Application.Disputes;

internal sealed record DisputeLedgerAccounts(
    LedgerAccountId PlatformCashId,
    LedgerAccountId VendorPayableId,
    LedgerAccountId ChargebackHoldId,
    LedgerAccountId GoodwillExpenseId);

internal interface IDisputeLedgerAccountProvider
{
    Task<DisputeLedgerAccounts> GetDisputeAccountsAsync(
        Guid vendorId,
        Currency currency,
        CancellationToken cancellationToken);
}

internal interface IDisputeReadRepository
{
    Task<ChargebackDto?> GetChargebackAsync(Guid chargebackId, CancellationToken cancellationToken);

    Task<SupportRefundRequestDto?> GetSupportRefundAsync(
        Guid supportRefundRequestId,
        CancellationToken cancellationToken);
}

internal static class DisputeDtoMapper
{
    public static ChargebackDto ToDto(Chargeback chargeback) =>
        new(
            chargeback.Id.Value,
            chargeback.PaymentIntentId.Value,
            chargeback.OrderGroupId,
            chargeback.SubOrderId,
            chargeback.VendorId,
            chargeback.ProviderDisputeReference.ProviderName,
            chargeback.ProviderDisputeReference.TransactionId,
            chargeback.DisputedAmount.MinorUnits,
            chargeback.DisputedAmount.Currency.Code,
            chargeback.ReasonCode,
            chargeback.Reason,
            chargeback.Status.ToString(),
            chargeback.HoldJournalEntryId?.Value,
            chargeback.OpenedAt,
            chargeback.EvidenceDueAt,
            chargeback.EvidenceSubmittedAt,
            [
                .. chargeback.Evidences.Select(e => new ChargebackEvidenceDto(
                    e.Id.Value,
                    e.EvidenceType,
                    e.Summary,
                    e.DocumentUri,
                    e.SubmittedBy,
                    e.SubmittedAt)),
            ]);

    public static SupportRefundRequestDto ToDto(SupportRefundRequest request) =>
        new(
            request.Id.Value,
            request.PaymentIntentId.Value,
            request.OrderGroupId,
            request.SubOrderId,
            request.BuyerId,
            request.VendorId,
            request.RefundAmount.MinorUnits,
            request.AgentLimitAtRequest.MinorUnits,
            request.RefundAmount.Currency.Code,
            request.FundingSource.ToString(),
            request.Status.ToString(),
            request.Reason,
            request.RequestedBy,
            request.RequestedByRole,
            request.ApprovedBy,
            request.ApprovedByRole,
            request.ApprovedAt,
            request.RejectedBy,
            request.RejectionReason,
            request.RejectedAt,
            request.RefundJournalEntryId?.Value,
            request.CreatedAt,
            [
                .. request.AuditEntries.Select(a => new SupportRefundAuditEntryDto(
                    a.Id.Value,
                    a.Action.ToString(),
                    a.ActorId,
                    a.ActorRole,
                    a.Note,
                    a.Amount.MinorUnits,
                    a.Amount.Currency.Code,
                    a.FundingSource.ToString(),
                    a.OccurredAt)),
            ]);
}
