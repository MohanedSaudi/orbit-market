using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Contracts.Dtos;

namespace Orbit.Modules.Inventory.Infrastructure.Reservations;

internal sealed class DapperReservationReadRepository(
    IDbConnectionFactory connectionFactory) : IReservationReadRepository
{
    private const string GetReservationSql = """
        SELECT id AS ReservationId,
               order_group_id AS OrderGroupId,
               buyer_id AS BuyerId,
               status AS Status,
               created_at AS CreatedAt,
               expires_at AS ExpiresAt,
               committed_at AS CommittedAt,
               released_at AS ReleasedAt,
               expired_at AS ExpiredAt,
               release_reason AS ReleaseReason
        FROM inventory.reservations
        WHERE id = @ReservationId
        LIMIT 1;
        """;

    private const string GetLinesSql = """
        SELECT id AS LineId,
               stock_item_id AS StockItemId,
               sku_id AS SkuId,
               quantity AS Quantity
        FROM inventory.reservation_lines
        WHERE reservation_id = @ReservationId
        ORDER BY sku_id ASC;
        """;

    public async Task<ReservationDto?> GetByIdAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        if (reservationId == Guid.Empty)
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        ReservationRow? header = await connection.QuerySingleOrDefaultAsync<ReservationRow>(
            new CommandDefinition(
                commandText: GetReservationSql,
                parameters: new { ReservationId = reservationId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (header is null)
        {
            return null;
        }

        IEnumerable<ReservationLineDto> lines = await connection.QueryAsync<ReservationLineDto>(
            new CommandDefinition(
                commandText: GetLinesSql,
                parameters: new { ReservationId = reservationId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return new ReservationDto(
            header.ReservationId,
            header.OrderGroupId,
            header.BuyerId,
            header.Status,
            header.CreatedAt,
            header.ExpiresAt,
            header.CommittedAt,
            header.ReleasedAt,
            header.ExpiredAt,
            header.ReleaseReason,
            [.. lines]);
    }

    private sealed class ReservationRow
    {
        public Guid ReservationId { get; init; }

        public Guid OrderGroupId { get; init; }

        public Guid BuyerId { get; init; }

        public string Status { get; init; } = string.Empty;

        public DateTimeOffset CreatedAt { get; init; }

        public DateTimeOffset ExpiresAt { get; init; }

        public DateTimeOffset? CommittedAt { get; init; }

        public DateTimeOffset? ReleasedAt { get; init; }

        public DateTimeOffset? ExpiredAt { get; init; }

        public string? ReleaseReason { get; init; }
    }
}
