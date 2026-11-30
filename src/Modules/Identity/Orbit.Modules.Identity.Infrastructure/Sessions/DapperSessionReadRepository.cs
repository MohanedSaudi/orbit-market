using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Identity.Domain.Sessions;

namespace Orbit.Modules.Identity.Infrastructure.Sessions;

internal sealed class DapperSessionReadRepository(
    IDbConnectionFactory connectionFactory,
    TimeProvider timeProvider) : ISessionReadRepository
{
    private const string GetActiveByUserSql = """
        SELECT id AS SessionId,
               user_id AS UserId,
               keycloak_session_id AS KeycloakSessionId,
               status AS Status,
               device_info AS DeviceInfo,
               ip_address AS IpAddress,
               started_at AS StartedAt,
               last_rotated_at AS LastRotatedAt,
               expires_at AS ExpiresAt,
               revoked_at AS RevokedAt
        FROM "identity".user_sessions
        WHERE user_id = @UserId
          AND status = @ActiveStatus
          AND expires_at > @UtcNow
        ORDER BY started_at DESC, id DESC;
        """;

    public async Task<IReadOnlyList<UserSessionDto>> GetActiveSessionsByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<UserSessionRow> rows = await connection.QueryAsync<UserSessionRow>(
            new CommandDefinition(
                commandText: GetActiveByUserSql,
                parameters: new
                {
                    UserId = userId,
                    ActiveStatus = nameof(SessionStatus.Active),
                    UtcNow = timeProvider.GetUtcNow()
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        List<UserSessionDto> result = [];
        foreach (UserSessionRow row in rows)
        {
            result.Add(new UserSessionDto(
                row.SessionId,
                row.UserId,
                row.KeycloakSessionId,
                row.Status,
                row.DeviceInfo,
                row.IpAddress,
                row.StartedAt,
                row.LastRotatedAt,
                row.ExpiresAt,
                row.RevokedAt));
        }

        return result;
    }

    private sealed class UserSessionRow
    {
        public Guid SessionId { get; init; }

        public Guid UserId { get; init; }

        public string KeycloakSessionId { get; init; } = string.Empty;

        public string Status { get; init; } = string.Empty;

        public string? DeviceInfo { get; init; }

        public string? IpAddress { get; init; }

        public DateTimeOffset StartedAt { get; init; }

        public DateTimeOffset? LastRotatedAt { get; init; }

        public DateTimeOffset ExpiresAt { get; init; }

        public DateTimeOffset? RevokedAt { get; init; }
    }
}
