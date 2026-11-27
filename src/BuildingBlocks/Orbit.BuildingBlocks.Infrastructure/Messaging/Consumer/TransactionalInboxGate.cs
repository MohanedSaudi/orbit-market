using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Nodes;

using Dapper;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

internal enum InboxAcquireOutcome
{
    Acquired = 0,
    Duplicate = 1,
    IdentityCollision = 2,
    ConflictRowMissing = 3
}

internal enum InboxVerificationOutcome
{
    NotFound = 0,
    VerifiedMatch = 1,
    IdentityCollision = 2
}

internal sealed record InboxIdentityResult(InboxAcquireOutcome Outcome, string? MismatchDetails = null);

/// <summary>
/// Single-statement PostgreSQL transactional inbox gate executing <c>INSERT ... ON CONFLICT (event_id) DO NOTHING</c>
/// inside the consumer-owned transaction. On conflict (0 rows affected), verifies persisted immutable identity metadata
/// (<c>type</c>, <c>version</c>, <c>aggregate_id</c>, <c>aggregate_version</c>, semantic JSON <c>payload</c>)
/// to distinguish legitimate duplicate deliveries from incompatible <c>EventId</c> collisions.
/// </summary>
internal sealed class TransactionalInboxGate(TimeProvider timeProvider)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public async Task<InboxIdentityResult> TryAcquireAsync(
        DbConnection connection,
        DbTransaction transaction,
        string schema,
        IntegrationEventEnvelope envelope,
        int commandTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(envelope);

        string validatedSchema = MessagingIdentifiers.ValidateSchemaName(schema);
        string insertSql = $"""
            INSERT INTO "{validatedSchema}".inbox_messages (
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
                @Version,
                @OccurredAt,
                @CorrelationId,
                @CausationId,
                @TraceParent,
                @AggregateId,
                @AggregateVersion,
                CAST(@Payload AS jsonb),
                @ProcessedAt,
                NULL)
            ON CONFLICT (event_id) DO NOTHING;
            """;

        int rowsAffected = await connection.ExecuteAsync(new CommandDefinition(
            commandText: insertSql,
            parameters: new
            {
                envelope.EventId,
                envelope.Type,
                envelope.Version,
                OccurredAt = envelope.OccurredAt.ToUniversalTime(),
                envelope.CorrelationId,
                envelope.CausationId,
                envelope.TraceParent,
                envelope.AggregateId,
                envelope.AggregateVersion,
                envelope.Payload,
                ProcessedAt = _timeProvider.GetUtcNow()
            },
            transaction: transaction,
            commandTimeout: commandTimeoutSeconds,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (rowsAffected == 1)
        {
            return new InboxIdentityResult(InboxAcquireOutcome.Acquired);
        }

        // Conflict detected: verify persisted identity fields before accepting as a legitimate duplicate.
        PersistedInboxIdentity? existing = await QueryPersistedIdentityAsync(
            connection,
            transaction,
            validatedSchema,
            envelope.EventId,
            commandTimeoutSeconds,
            cancellationToken).ConfigureAwait(false);

        if (existing is null)
        {
            return new InboxIdentityResult(
                InboxAcquireOutcome.ConflictRowMissing,
                $"Conflicting inbox row '{envelope.EventId}' disappeared before identity verification.");
        }

        return CompareIdentity(existing, envelope, out string? mismatch)
            ? new InboxIdentityResult(InboxAcquireOutcome.Duplicate)
            : new InboxIdentityResult(InboxAcquireOutcome.IdentityCollision, mismatch);
    }

    public static async Task<(InboxVerificationOutcome Outcome, string? MismatchDetails)> VerifyCommittedRecordAsync(
        DbConnection freshConnection,
        string schema,
        IntegrationEventEnvelope envelope,
        int commandTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(freshConnection);
        ArgumentNullException.ThrowIfNull(envelope);

        string validatedSchema = MessagingIdentifiers.ValidateSchemaName(schema);
        PersistedInboxIdentity? existing = await QueryPersistedIdentityAsync(
            freshConnection,
            transaction: null,
            validatedSchema,
            envelope.EventId,
            commandTimeoutSeconds,
            cancellationToken).ConfigureAwait(false);

        if (existing is null)
        {
            return (InboxVerificationOutcome.NotFound, null);
        }

        return CompareIdentity(existing, envelope, out string? mismatch)
            ? (InboxVerificationOutcome.VerifiedMatch, null)
            : (InboxVerificationOutcome.IdentityCollision, mismatch);
    }

    private static Task<PersistedInboxIdentity?> QueryPersistedIdentityAsync(
        DbConnection connection,
        DbTransaction? transaction,
        string validatedSchema,
        Guid eventId,
        int commandTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        string selectSql = $"""
            SELECT type AS Type,
                   version AS Version,
                   aggregate_id AS AggregateId,
                   aggregate_version AS AggregateVersion,
                   payload::text AS Payload
            FROM "{validatedSchema}".inbox_messages
            WHERE event_id = @EventId;
            """;

        return connection.QuerySingleOrDefaultAsync<PersistedInboxIdentity>(new CommandDefinition(
            commandText: selectSql,
            parameters: new { EventId = eventId },
            transaction: transaction,
            commandTimeout: commandTimeoutSeconds,
            cancellationToken: cancellationToken));
    }

    private static bool CompareIdentity(
        PersistedInboxIdentity persisted,
        IntegrationEventEnvelope incoming,
        out string? mismatch)
    {
        if (!string.Equals(persisted.Type, incoming.Type, StringComparison.Ordinal))
        {
            mismatch = $"EventId '{incoming.EventId}' type mismatch: persisted '{persisted.Type}' vs incoming '{incoming.Type}'.";
            return false;
        }

        if (persisted.Version != incoming.Version)
        {
            mismatch = $"EventId '{incoming.EventId}' version mismatch: persisted v{persisted.Version} vs incoming v{incoming.Version}.";
            return false;
        }

        if (!string.Equals(persisted.AggregateId, incoming.AggregateId, StringComparison.Ordinal))
        {
            mismatch = $"EventId '{incoming.EventId}' aggregate_id mismatch: persisted '{persisted.AggregateId}' vs incoming '{incoming.AggregateId}'.";
            return false;
        }

        if (persisted.AggregateVersion != incoming.AggregateVersion)
        {
            mismatch = $"EventId '{incoming.EventId}' aggregate_version mismatch: persisted {persisted.AggregateVersion} vs incoming {incoming.AggregateVersion}.";
            return false;
        }

        if (!AreJsonPayloadsSemanticallyEqual(persisted.Payload, incoming.Payload))
        {
            mismatch = $"EventId '{incoming.EventId}' semantic payload mismatch for event '{incoming.Type}' v{incoming.Version}.";
            return false;
        }

        mismatch = null;
        return true;
    }

    private static bool AreJsonPayloadsSemanticallyEqual(string persistedJson, string incomingJson)
    {
        try
        {
            JsonNode? left = JsonNode.Parse(persistedJson);
            JsonNode? right = JsonNode.Parse(incomingJson);
            return JsonNode.DeepEquals(left, right);
        }
        catch (JsonException)
        {
            return string.Equals(persistedJson.Trim(), incomingJson.Trim(), StringComparison.Ordinal);
        }
    }

    private sealed class PersistedInboxIdentity
    {
        public string Type { get; init; } = string.Empty;

        public int Version { get; init; }

        public string AggregateId { get; init; } = string.Empty;

        public long AggregateVersion { get; init; }

        public string Payload { get; init; } = string.Empty;
    }
}
