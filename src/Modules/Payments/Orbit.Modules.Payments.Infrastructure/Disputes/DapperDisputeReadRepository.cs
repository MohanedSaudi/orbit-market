using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Disputes;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Infrastructure.Disputes;

internal sealed class DapperDisputeReadRepository(IDbConnectionFactory connectionFactory)
    : IDisputeReadRepository
{
    private const string ChargebackSql = """
        SELECT
            id AS ChargebackId,
            payment_intent_id AS PaymentIntentId,
            order_group_id AS OrderGroupId,
            sub_order_id AS SubOrderId,
            vendor_id AS VendorId,
            provider_name AS ProviderName,
            provider_dispute_id AS ProviderDisputeId,
            disputed_amount_minor_units AS DisputedAmountMinorUnits,
            currency_code AS CurrencyCode,
            reason_code AS ReasonCode,
            reason AS Reason,
            status AS Status,
            hold_journal_entry_id AS HoldJournalEntryId,
            opened_at AS OpenedAt,
            evidence_due_at AS EvidenceDueAt,
            evidence_submitted_at AS EvidenceSubmittedAt
        FROM payments.chargebacks
        WHERE id = @ChargebackId;

        SELECT
            id AS EvidenceId,
            evidence_type AS EvidenceType,
            summary AS Summary,
            document_uri AS DocumentUri,
            submitted_by AS SubmittedBy,
            submitted_at AS SubmittedAt
        FROM payments.chargeback_evidences
        WHERE chargeback_id = @ChargebackId
        ORDER BY submitted_at ASC, id ASC;
        """;

    private const string SupportRefundSql = """
        SELECT
            id AS SupportRefundRequestId,
            payment_intent_id AS PaymentIntentId,
            order_group_id AS OrderGroupId,
            sub_order_id AS SubOrderId,
            buyer_id AS BuyerId,
            vendor_id AS VendorId,
            refund_amount_minor_units AS RefundAmountMinorUnits,
            agent_limit_minor_units AS AgentLimitMinorUnits,
            currency_code AS CurrencyCode,
            funding_source AS FundingSource,
            status AS Status,
            reason AS Reason,
            requested_by AS RequestedBy,
            requested_by_role AS RequestedByRole,
            approved_by AS ApprovedBy,
            approved_by_role AS ApprovedByRole,
            approved_at AS ApprovedAt,
            rejected_by AS RejectedBy,
            rejection_reason AS RejectionReason,
            rejected_at AS RejectedAt,
            refund_journal_entry_id AS RefundJournalEntryId,
            created_at AS CreatedAt
        FROM payments.support_refund_requests
        WHERE id = @SupportRefundRequestId;

        SELECT
            id AS AuditEntryId,
            action AS Action,
            actor_id AS ActorId,
            actor_role AS ActorRole,
            note AS Note,
            amount_minor_units AS AmountMinorUnits,
            currency_code AS CurrencyCode,
            funding_source AS FundingSource,
            occurred_at AS OccurredAt
        FROM payments.support_refund_audit_entries
        WHERE support_refund_request_id = @SupportRefundRequestId
        ORDER BY occurred_at ASC, id ASC;
        """;

    public async Task<ChargebackDto?> GetChargebackAsync(Guid chargebackId, CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        using SqlMapper.GridReader reader = await connection
            .QueryMultipleAsync(new CommandDefinition(
                ChargebackSql,
                new { ChargebackId = chargebackId },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        ChargebackRow? row = await reader.ReadSingleOrDefaultAsync<ChargebackRow>().ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        IEnumerable<ChargebackEvidenceRow> evidenceRows = await reader
            .ReadAsync<ChargebackEvidenceRow>()
            .ConfigureAwait(false);
        IReadOnlyList<ChargebackEvidenceDto> evidences = [.. evidenceRows.Select(static r => r.ToDto())];

        return new ChargebackDto(
            row.ChargebackId,
            row.PaymentIntentId,
            row.OrderGroupId,
            row.SubOrderId,
            row.VendorId,
            row.ProviderName,
            row.ProviderDisputeId,
            row.DisputedAmountMinorUnits,
            row.CurrencyCode,
            row.ReasonCode,
            row.Reason,
            row.Status,
            row.HoldJournalEntryId,
            row.OpenedAt,
            row.EvidenceDueAt,
            row.EvidenceSubmittedAt,
            evidences);
    }

    public async Task<SupportRefundRequestDto?> GetSupportRefundAsync(
        Guid supportRefundRequestId,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        using SqlMapper.GridReader reader = await connection
            .QueryMultipleAsync(new CommandDefinition(
                SupportRefundSql,
                new { SupportRefundRequestId = supportRefundRequestId },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        SupportRefundRow? row = await reader.ReadSingleOrDefaultAsync<SupportRefundRow>().ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        IEnumerable<SupportRefundAuditEntryRow> auditRows = await reader
            .ReadAsync<SupportRefundAuditEntryRow>()
            .ConfigureAwait(false);
        IReadOnlyList<SupportRefundAuditEntryDto> auditEntries = [.. auditRows.Select(static r => r.ToDto())];

        return new SupportRefundRequestDto(
            row.SupportRefundRequestId,
            row.PaymentIntentId,
            row.OrderGroupId,
            row.SubOrderId,
            row.BuyerId,
            row.VendorId,
            row.RefundAmountMinorUnits,
            row.AgentLimitMinorUnits,
            row.CurrencyCode,
            row.FundingSource,
            row.Status,
            row.Reason,
            row.RequestedBy,
            row.RequestedByRole,
            row.ApprovedBy,
            row.ApprovedByRole,
            row.ApprovedAt,
            row.RejectedBy,
            row.RejectionReason,
            row.RejectedAt,
            row.RefundJournalEntryId,
            row.CreatedAt,
            auditEntries);
    }

    private sealed class ChargebackRow
    {
        public Guid ChargebackId { get; init; }
        public Guid PaymentIntentId { get; init; }
        public Guid OrderGroupId { get; init; }
        public Guid SubOrderId { get; init; }
        public Guid VendorId { get; init; }
        public string ProviderName { get; init; } = string.Empty;
        public string ProviderDisputeId { get; init; } = string.Empty;
        public long DisputedAmountMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public string ReasonCode { get; init; } = string.Empty;
        public string Reason { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public Guid? HoldJournalEntryId { get; init; }
        public DateTimeOffset OpenedAt { get; init; }
        public DateTimeOffset? EvidenceDueAt { get; init; }
        public DateTimeOffset? EvidenceSubmittedAt { get; init; }
    }

    private sealed class SupportRefundRow
    {
        public Guid SupportRefundRequestId { get; init; }
        public Guid PaymentIntentId { get; init; }
        public Guid OrderGroupId { get; init; }
        public Guid SubOrderId { get; init; }
        public Guid BuyerId { get; init; }
        public Guid VendorId { get; init; }
        public long RefundAmountMinorUnits { get; init; }
        public long AgentLimitMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public string FundingSource { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string Reason { get; init; } = string.Empty;
        public Guid RequestedBy { get; init; }
        public string RequestedByRole { get; init; } = string.Empty;
        public Guid? ApprovedBy { get; init; }
        public string? ApprovedByRole { get; init; }
        public DateTimeOffset? ApprovedAt { get; init; }
        public Guid? RejectedBy { get; init; }
        public string? RejectionReason { get; init; }
        public DateTimeOffset? RejectedAt { get; init; }
        public Guid? RefundJournalEntryId { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
    }

    private sealed class ChargebackEvidenceRow
    {
        public Guid EvidenceId { get; init; }
        public string EvidenceType { get; init; } = string.Empty;
        public string Summary { get; init; } = string.Empty;
        public string? DocumentUri { get; init; }
        public Guid SubmittedBy { get; init; }
        public DateTimeOffset SubmittedAt { get; init; }

        public ChargebackEvidenceDto ToDto() => new(
            EvidenceId,
            EvidenceType,
            Summary,
            DocumentUri,
            SubmittedBy,
            SubmittedAt);
    }

    private sealed class SupportRefundAuditEntryRow
    {
        public Guid AuditEntryId { get; init; }
        public string Action { get; init; } = string.Empty;
        public Guid ActorId { get; init; }
        public string ActorRole { get; init; } = string.Empty;
        public string Note { get; init; } = string.Empty;
        public long AmountMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public string FundingSource { get; init; } = string.Empty;
        public DateTimeOffset OccurredAt { get; init; }

        public SupportRefundAuditEntryDto ToDto() => new(
            AuditEntryId,
            Action,
            ActorId,
            ActorRole,
            Note,
            AmountMinorUnits,
            CurrencyCode,
            FundingSource,
            OccurredAt);
    }
}
