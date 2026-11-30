using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Roles.GetUserRoles;

namespace Orbit.Modules.Identity.Infrastructure.Roles;

internal sealed class DapperRoleAssignmentReadRepository(
    IDbConnectionFactory connectionFactory) : IRoleAssignmentReadRepository
{
    private const string GetByUserIdSql = """
        SELECT up.id AS UserId,
               COALESCE(ra.roles, ARRAY[]::text[]) AS Roles,
               COALESCE(ra.is_suspended, FALSE) AS IsSuspended,
               ra.suspended_at AS SuspendedAt,
               ra.suspension_reason AS SuspensionReason
        FROM "identity".user_profiles up
        LEFT JOIN "identity".role_assignments ra ON ra.user_id = up.id
        WHERE up.id = @UserId
        LIMIT 1;
        """;

    public async Task<GetUserRolesResponse?> GetByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        UserRolesRow? row = await connection.QuerySingleOrDefaultAsync<UserRolesRow>(
            new CommandDefinition(
                commandText: GetByUserIdSql,
                parameters: new { UserId = userId },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        return new GetUserRolesResponse(
            row.UserId,
            row.Roles ?? [],
            row.IsSuspended,
            row.SuspendedAt,
            row.SuspensionReason);
    }

    private sealed class UserRolesRow
    {
        public Guid UserId { get; init; }

        public string[]? Roles { get; init; }

        public bool IsSuspended { get; init; }

        public DateTimeOffset? SuspendedAt { get; init; }

        public string? SuspensionReason { get; init; }
    }
}
