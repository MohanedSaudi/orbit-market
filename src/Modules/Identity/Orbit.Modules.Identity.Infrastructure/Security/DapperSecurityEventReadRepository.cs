using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Contracts.Dtos;

namespace Orbit.Modules.Identity.Infrastructure.Security;

internal sealed class DapperSecurityEventReadRepository(
    IDbConnectionFactory connectionFactory) : ISecurityEventReadRepository
{
    private const string ListSecurityEventsSql = """
        SELECT id AS IncidentId,
               user_id AS UserId,
               session_id AS SessionId,
               severity AS Severity,
               event_type AS EventType,
               event_summary AS Summary,
               event_ip_address AS IpAddress,
               event_user_agent AS UserAgent,
               event_occurred_at AS EventOccurredAt,
               occurred_at AS OccurredAt,
               resolved_at AS ResolvedAt,
               resolution_note AS ResolutionNote
        FROM "identity".security_incidents
        WHERE (@UserId IS NULL OR user_id = @UserId)
          AND (@EventType IS NULL OR event_type = @EventType)
          AND (@CursorOccurredAt IS NULL OR (occurred_at, id) < (@CursorOccurredAt, @CursorId))
        ORDER BY occurred_at DESC, id DESC
        LIMIT @FetchLimit;
        """;

    public async Task<SecurityEventPage> ListAsync(
        Guid? userId,
        string? eventType,
        int pageSize,
        DateTimeOffset? cursorOccurredAt,
        Guid? cursorId,
        CancellationToken cancellationToken)
    {
        await using DbConnection connection = await connectionFactory
            .OpenReadConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<SecurityIncidentRow> rows = await connection.QueryAsync<SecurityIncidentRow>(
            new CommandDefinition(
                commandText: ListSecurityEventsSql,
                parameters: new
                {
                    UserId = userId,
                    EventType = eventType,
                    CursorOccurredAt = cursorOccurredAt,
                    CursorId = cursorId,
                    FetchLimit = pageSize + 1,
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        List<SecurityIncidentRow> materialized = rows.AsList();
        bool hasMore = materialized.Count > pageSize;
        if (hasMore)
        {
            materialized.RemoveAt(materialized.Count - 1);
        }

        List<SecurityIncidentDto> items = new(materialized.Count);
        foreach (SecurityIncidentRow row in materialized)
        {
            items.Add(new SecurityIncidentDto(
                row.IncidentId,
                row.UserId,
                row.SessionId,
                row.Severity,
                new SecurityEventDto(
                    row.EventType,
                    row.Summary,
                    row.IpAddress,
                    row.UserAgent,
                    row.EventOccurredAt),
                row.OccurredAt,
                row.ResolvedAt,
                row.ResolutionNote));
        }

        SecurityIncidentDto? last = hasMore && items.Count > 0 ? items[^1] : null;
        return new SecurityEventPage(items, last?.OccurredAt, last?.IncidentId, hasMore);
    }

    private sealed class SecurityIncidentRow
    {
        public Guid IncidentId { get; init; }

        public Guid UserId { get; init; }

        public Guid? SessionId { get; init; }

        public string Severity { get; init; } = string.Empty;

        public string EventType { get; init; } = string.Empty;

        public string Summary { get; init; } = string.Empty;

        public string? IpAddress { get; init; }

        public string? UserAgent { get; init; }

        public DateTimeOffset EventOccurredAt { get; init; }

        public DateTimeOffset OccurredAt { get; init; }

        public DateTimeOffset? ResolvedAt { get; init; }

        public string? ResolutionNote { get; init; }
    }
}
