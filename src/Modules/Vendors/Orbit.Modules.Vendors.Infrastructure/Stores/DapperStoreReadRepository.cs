using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Infrastructure.Stores;

internal sealed class DapperStoreReadRepository(
    IDbConnectionFactory connectionFactory) : IStoreReadRepository
{
    private const string GetByIdSql = """
        SELECT id AS Id,
               application_id AS ApplicationId,
               name AS Name,
               name_ar AS NameAr,
               status AS Status,
               return_policy AS ReturnPolicy,
               shipping_policy AS ShippingPolicy,
               support_email AS SupportEmail,
               support_phone AS SupportPhone,
               created_at AS CreatedAt
        FROM "vendors".stores
        WHERE id = @StoreId
        LIMIT 1;
        """;

    private const string IsStoreActiveSql = """
        SELECT EXISTS (
            SELECT 1
            FROM "vendors".stores
            WHERE id = @StoreId AND status = 'Active'
        );
        """;

    private const string IsStoreMemberSql = """
        SELECT EXISTS (
            SELECT 1
            FROM "vendors".store_members sm
            INNER JOIN "vendors".stores s ON s.id = sm.store_id
            WHERE sm.store_id = @StoreId
              AND sm.user_id = @UserId
              AND sm.status = 'Active'
              AND s.status = 'Active'
        );
        """;

    public async Task<StoreDto?> GetByIdAsync(Guid storeId, CancellationToken cancellationToken)
    {
        if (storeId == Guid.Empty)
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        StoreRow? row = await connection.QuerySingleOrDefaultAsync<StoreRow>(
            new CommandDefinition(
                commandText: GetByIdSql,
                parameters: new { StoreId = storeId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row is null
            ? null
            : new StoreDto(
                row.Id,
                row.ApplicationId,
                row.Name,
                row.NameAr,
                row.Status,
                row.ReturnPolicy,
                row.ShippingPolicy,
                row.SupportEmail,
                row.SupportPhone,
                row.CreatedAt);
    }

    public async Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken)
    {
        if (storeId == Guid.Empty)
        {
            return false;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                commandText: IsStoreActiveSql,
                parameters: new { StoreId = storeId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken)
    {
        if (storeId == Guid.Empty || userId == Guid.Empty)
        {
            return false;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                commandText: IsStoreMemberSql,
                parameters: new { StoreId = storeId, UserId = userId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private sealed class StoreRow
    {
        public Guid Id { get; init; }

        public Guid ApplicationId { get; init; }

        public string Name { get; init; } = string.Empty;

        public string? NameAr { get; init; }

        public string Status { get; init; } = string.Empty;

        public string? ReturnPolicy { get; init; }

        public string? ShippingPolicy { get; init; }

        public string? SupportEmail { get; init; }

        public string? SupportPhone { get; init; }

        public DateTimeOffset CreatedAt { get; init; }
    }
}
