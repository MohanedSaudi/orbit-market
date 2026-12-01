using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Application.StoreCopies;
using Orbit.Modules.Catalog.Contracts.Dtos;

namespace Orbit.Modules.Catalog.Infrastructure.StoreCopies;

internal sealed class DapperStoreSummaryReadRepository(
    IDbConnectionFactory connectionFactory) : IStoreSummaryReadRepository
{
    private const string GetByIdSql = """
        SELECT id AS StoreId,
               name AS Name,
               name_ar AS NameAr,
               is_active AS IsActive,
               refreshed_at AS RefreshedAt
        FROM "catalog".store_summaries
        WHERE id = @StoreId
        LIMIT 1;
        """;

    public async Task<StoreSummaryDto?> GetByIdAsync(Guid storeId, CancellationToken cancellationToken)
    {
        if (storeId == Guid.Empty)
        {
            return null;
        }

        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        StoreSummaryRow? row = await connection.QuerySingleOrDefaultAsync<StoreSummaryRow>(
            new CommandDefinition(
                commandText: GetByIdSql,
                parameters: new { StoreId = storeId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return row is null
            ? null
            : new StoreSummaryDto(
                row.StoreId,
                row.Name,
                row.NameAr,
                row.IsActive,
                row.RefreshedAt);
    }

    private sealed class StoreSummaryRow
    {
        public Guid StoreId { get; init; }

        public string Name { get; init; } = string.Empty;

        public string? NameAr { get; init; }

        public bool IsActive { get; init; }

        public DateTimeOffset RefreshedAt { get; init; }
    }
}
