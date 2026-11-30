using System.Data;
using System.Data.Common;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Orbit.Modules.Identity.Application.Abstractions;

namespace Orbit.Modules.Identity.Infrastructure.Persistence;

internal sealed class IdentityInbox(
    IdentityDbContext dbContext,
    TimeProvider timeProvider) : IIdentityInbox
{
    private const string InsertInboxSql = """
        INSERT INTO "identity".inbox_messages (
            event_id,
            type,
            version,
            occurred_at,
            correlation_id,
            causation_id,
            trace_parent,
            aggregate_id,
            aggregate_version,
            payload,
            processed_at,
            error)
        VALUES (
            @EventId,
            @Type,
            1,
            @OccurredAt,
            NULL,
            NULL,
            NULL,
            @AggregateId,
            0,
            CAST(@Payload AS jsonb),
            @ProcessedAt,
            NULL)
        ON CONFLICT (event_id) DO NOTHING;
        """;

    public async Task<bool> TryAcquireAsync(
        Guid eventId,
        string eventType,
        DateTimeOffset occurredAt,
        string aggregateId,
        string payloadJson,
        CancellationToken cancellationToken)
    {
        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        DbTransaction? transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();

        int rowsAffected = await connection.ExecuteAsync(
            new CommandDefinition(
                commandText: InsertInboxSql,
                parameters: new
                {
                    EventId = eventId,
                    Type = eventType,
                    OccurredAt = occurredAt.ToUniversalTime(),
                    AggregateId = aggregateId,
                    Payload = payloadJson,
                    ProcessedAt = timeProvider.GetUtcNow()
                },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rowsAffected == 1;
    }
}
