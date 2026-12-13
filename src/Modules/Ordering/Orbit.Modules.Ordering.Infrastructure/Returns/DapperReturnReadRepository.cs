using System.Data.Common;
using System.Text.Json;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Application.Returns;

namespace Orbit.Modules.Ordering.Infrastructure.Returns;

internal sealed class DapperReturnReadRepository(
    IDbConnectionFactory connectionFactory) : IReturnReadRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private const string GetByIdSql = """
        SELECT id AS ReturnRequestId,
               sub_order_id AS SubOrderId,
               order_group_id AS OrderGroupId,
               buyer_id AS BuyerId,
               store_id AS StoreId,
               status AS Status,
               reason AS Reason,
               details AS Details,
               photo_urls::text AS PhotoUrlsJson,
               max_refundable_minor_units AS MaxRefundableMinorUnits,
               refund_minor_units AS RefundMinorUnits,
               currency_code AS CurrencyCode,
               requested_at AS RequestedAt,
               approved_at AS ApprovedAt,
               rejected_at AS RejectedAt,
               rejection_reason AS RejectionReason,
               completed_at AS CompletedAt,
               resolution_note AS ResolutionNote
        FROM ordering.return_requests
        WHERE id = @ReturnRequestId
        LIMIT 1;
        """;

    private const string ListVendorReturnsSql = """
        SELECT id AS ReturnRequestId,
               sub_order_id AS SubOrderId,
               order_group_id AS OrderGroupId,
               buyer_id AS BuyerId,
               store_id AS StoreId,
               status AS Status,
               reason AS Reason,
               details AS Details,
               photo_urls::text AS PhotoUrlsJson,
               max_refundable_minor_units AS MaxRefundableMinorUnits,
               refund_minor_units AS RefundMinorUnits,
               currency_code AS CurrencyCode,
               requested_at AS RequestedAt,
               approved_at AS ApprovedAt,
               rejected_at AS RejectedAt,
               rejection_reason AS RejectionReason,
               completed_at AS CompletedAt,
               resolution_note AS ResolutionNote
        FROM ordering.return_requests
        WHERE store_id = @StoreId
          AND (@Status IS NULL OR status = @Status)
        ORDER BY requested_at DESC, id DESC
        LIMIT @Limit;
        """;

    public async Task<ReturnRequestResponse?> GetByIdAsync(Guid returnRequestId, CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        ReturnRow? row = await connection.QuerySingleOrDefaultAsync<ReturnRow>(
            new CommandDefinition(
                commandText: GetByIdSql,
                parameters: new { ReturnRequestId = returnRequestId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row is null ? null : MapRow(row);
    }

    public async Task<IReadOnlyList<ReturnRequestResponse>> ListVendorReturnsAsync(
        Guid storeId,
        string? statusFilter,
        int limit,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<ReturnRow> rows = await connection.QueryAsync<ReturnRow>(
            new CommandDefinition(
                commandText: ListVendorReturnsSql,
                parameters: new { StoreId = storeId, Status = statusFilter, Limit = limit },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows.Select(MapRow)];
    }

    private static ReturnRequestResponse MapRow(ReturnRow row)
    {
        IReadOnlyList<string> photos = string.IsNullOrWhiteSpace(row.PhotoUrlsJson)
            ? []
            : (JsonSerializer.Deserialize<List<string>>(row.PhotoUrlsJson, JsonOptions) ?? []);

        return new ReturnRequestResponse(
            row.ReturnRequestId,
            row.SubOrderId,
            row.OrderGroupId,
            row.BuyerId,
            row.StoreId,
            row.Status,
            row.Reason,
            row.Details,
            photos,
            row.MaxRefundableMinorUnits,
            row.RefundMinorUnits,
            row.CurrencyCode,
            row.RequestedAt,
            row.ApprovedAt,
            row.RejectedAt,
            row.RejectionReason,
            row.CompletedAt,
            row.ResolutionNote);
    }

    private sealed class ReturnRow
    {
        public Guid ReturnRequestId { get; init; }
        public Guid SubOrderId { get; init; }
        public Guid OrderGroupId { get; init; }
        public Guid BuyerId { get; init; }
        public Guid StoreId { get; init; }
        public string Status { get; init; } = string.Empty;
        public string Reason { get; init; } = string.Empty;
        public string? Details { get; init; }
        public string? PhotoUrlsJson { get; init; }
        public long MaxRefundableMinorUnits { get; init; }
        public long? RefundMinorUnits { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public DateTimeOffset RequestedAt { get; init; }
        public DateTimeOffset? ApprovedAt { get; init; }
        public DateTimeOffset? RejectedAt { get; init; }
        public string? RejectionReason { get; init; }
        public DateTimeOffset? CompletedAt { get; init; }
        public string? ResolutionNote { get; init; }
    }
}
