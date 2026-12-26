using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Infrastructure.Payouts;

internal sealed class DapperPayoutBatchReadRepository(IDbConnectionFactory connectionFactory)
    : IPayoutBatchReadRepository
{
    private const string ListBatchesSql = """
        SELECT
            id AS Id,
            idempotency_key AS IdempotencyKey,
            currency_code AS CurrencyCode,
            total_amount_minor_units AS TotalAmountMinorUnits,
            status AS Status,
            built_by AS BuiltBy,
            built_at AS BuiltAt,
            reviewed_by AS ReviewedBy,
            reviewed_at AS ReviewedAt,
            approved_by AS ApprovedBy,
            approved_at AS ApprovedAt,
            sending_started_at AS SendingStartedAt,
            completed_at AS CompletedAt
        FROM payments.payout_batches
        ORDER BY built_at DESC, id DESC;

        SELECT
            id AS Id,
            payout_batch_id AS PayoutBatchId,
            vendor_id AS VendorId,
            bank_account_id AS BankAccountId,
            masked_iban AS MaskedIban,
            amount_minor_units AS AmountMinorUnits,
            amount_currency_code AS CurrencyCode,
            line_idempotency_key AS LineIdempotencyKey,
            status AS Status,
            bank_transfer_reference AS BankTransferReference,
            ledger_journal_entry_id AS LedgerJournalEntryId,
            failure_reason AS FailureReason,
            processed_at AS ProcessedAt
        FROM payments.payout_lines
        ORDER BY id ASC;
        """;

    private const string ListBatchesByStatusSql = """
        SELECT
            id AS Id,
            idempotency_key AS IdempotencyKey,
            currency_code AS CurrencyCode,
            total_amount_minor_units AS TotalAmountMinorUnits,
            status AS Status,
            built_by AS BuiltBy,
            built_at AS BuiltAt,
            reviewed_by AS ReviewedBy,
            reviewed_at AS ReviewedAt,
            approved_by AS ApprovedBy,
            approved_at AS ApprovedAt,
            sending_started_at AS SendingStartedAt,
            completed_at AS CompletedAt
        FROM payments.payout_batches
        WHERE LOWER(status) = @Status
        ORDER BY built_at DESC, id DESC;

        SELECT
            id AS Id,
            payout_batch_id AS PayoutBatchId,
            vendor_id AS VendorId,
            bank_account_id AS BankAccountId,
            masked_iban AS MaskedIban,
            amount_minor_units AS AmountMinorUnits,
            amount_currency_code AS CurrencyCode,
            line_idempotency_key AS LineIdempotencyKey,
            status AS Status,
            bank_transfer_reference AS BankTransferReference,
            ledger_journal_entry_id AS LedgerJournalEntryId,
            failure_reason AS FailureReason,
            processed_at AS ProcessedAt
        FROM payments.payout_lines
        WHERE payout_batch_id IN (
            SELECT id
            FROM payments.payout_batches
            WHERE LOWER(status) = @Status
        )
        ORDER BY id ASC;
        """;

    private const string GetBatchByIdSql = """
        SELECT
            id AS Id,
            idempotency_key AS IdempotencyKey,
            currency_code AS CurrencyCode,
            total_amount_minor_units AS TotalAmountMinorUnits,
            status AS Status,
            built_by AS BuiltBy,
            built_at AS BuiltAt,
            reviewed_by AS ReviewedBy,
            reviewed_at AS ReviewedAt,
            approved_by AS ApprovedBy,
            approved_at AS ApprovedAt,
            sending_started_at AS SendingStartedAt,
            completed_at AS CompletedAt
        FROM payments.payout_batches
        WHERE id = @BatchId;

        SELECT
            id AS Id,
            payout_batch_id AS PayoutBatchId,
            vendor_id AS VendorId,
            bank_account_id AS BankAccountId,
            masked_iban AS MaskedIban,
            amount_minor_units AS AmountMinorUnits,
            amount_currency_code AS CurrencyCode,
            line_idempotency_key AS LineIdempotencyKey,
            status AS Status,
            bank_transfer_reference AS BankTransferReference,
            ledger_journal_entry_id AS LedgerJournalEntryId,
            failure_reason AS FailureReason,
            processed_at AS ProcessedAt
        FROM payments.payout_lines
        WHERE payout_batch_id = @BatchId
        ORDER BY id ASC;
        """;

    public async Task<IReadOnlyList<PayoutBatchDto>> ListBatchesAsync(
        string? status,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        CommandDefinition command = string.IsNullOrWhiteSpace(status)
            ? new CommandDefinition(ListBatchesSql, cancellationToken: cancellationToken)
            : new CommandDefinition(
                ListBatchesByStatusSql,
                new { Status = status.Trim().ToLowerInvariant() },
                cancellationToken: cancellationToken);

        using SqlMapper.GridReader reader = await connection
            .QueryMultipleAsync(command)
            .ConfigureAwait(false);

        List<PayoutBatchRow> batchRows = [.. await reader.ReadAsync<PayoutBatchRow>().ConfigureAwait(false)];
        IEnumerable<PayoutLineRow> lineRows = await reader.ReadAsync<PayoutLineRow>().ConfigureAwait(false);

        Dictionary<Guid, List<PayoutLineDto>> linesByBatch = [];
        foreach (PayoutLineRow lineRow in lineRows)
        {
            if (!linesByBatch.TryGetValue(lineRow.PayoutBatchId, out List<PayoutLineDto>? list))
            {
                list = [];
                linesByBatch[lineRow.PayoutBatchId] = list;
            }

            list.Add(lineRow.ToDto());
        }

        List<PayoutBatchDto> result = new(batchRows.Count);
        foreach (PayoutBatchRow batchRow in batchRows)
        {
            IReadOnlyList<PayoutLineDto> lines = linesByBatch.TryGetValue(batchRow.Id, out List<PayoutLineDto>? list)
                ? list
                : [];
            result.Add(batchRow.ToDto(lines));
        }

        return result;
    }

    public async Task<PayoutBatchDto?> GetBatchByIdAsync(
        Guid batchId,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        using SqlMapper.GridReader reader = await connection
            .QueryMultipleAsync(new CommandDefinition(
                GetBatchByIdSql,
                new { BatchId = batchId },
                cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        PayoutBatchRow? batchRow = await reader.ReadSingleOrDefaultAsync<PayoutBatchRow>().ConfigureAwait(false);
        if (batchRow is null)
        {
            return null;
        }

        IEnumerable<PayoutLineRow> lineRows = await reader.ReadAsync<PayoutLineRow>().ConfigureAwait(false);
        IReadOnlyList<PayoutLineDto> lines = [.. lineRows.Select(static r => r.ToDto())];

        return batchRow.ToDto(lines);
    }

    private sealed class PayoutBatchRow
    {
        public Guid Id { get; init; }
        public string IdempotencyKey { get; init; } = string.Empty;
        public string CurrencyCode { get; init; } = string.Empty;
        public long TotalAmountMinorUnits { get; init; }
        public string Status { get; init; } = string.Empty;
        public Guid? BuiltBy { get; init; }
        public DateTimeOffset BuiltAt { get; init; }
        public Guid? ReviewedBy { get; init; }
        public DateTimeOffset? ReviewedAt { get; init; }
        public Guid? ApprovedBy { get; init; }
        public DateTimeOffset? ApprovedAt { get; init; }
        public DateTimeOffset? SendingStartedAt { get; init; }
        public DateTimeOffset? CompletedAt { get; init; }

        public PayoutBatchDto ToDto(IReadOnlyList<PayoutLineDto> lines) => new(
            Id,
            IdempotencyKey,
            CurrencyCode,
            TotalAmountMinorUnits,
            Status,
            BuiltBy,
            BuiltAt,
            ReviewedBy,
            ReviewedAt,
            ApprovedBy,
            ApprovedAt,
            SendingStartedAt,
            CompletedAt,
            lines);
    }

    private sealed class PayoutLineRow
    {
        public Guid Id { get; init; }
        public Guid PayoutBatchId { get; init; }
        public Guid VendorId { get; init; }
        public Guid BankAccountId { get; init; }
        public string MaskedIban { get; init; } = string.Empty;
        public long AmountMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public string LineIdempotencyKey { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string? BankTransferReference { get; init; }
        public Guid? LedgerJournalEntryId { get; init; }
        public string? FailureReason { get; init; }
        public DateTimeOffset? ProcessedAt { get; init; }

        public PayoutLineDto ToDto() => new(
            Id,
            VendorId,
            BankAccountId,
            MaskedIban,
            AmountMinorUnits,
            CurrencyCode,
            LineIdempotencyKey,
            Status,
            BankTransferReference,
            LedgerJournalEntryId,
            FailureReason,
            ProcessedAt);
    }
}
