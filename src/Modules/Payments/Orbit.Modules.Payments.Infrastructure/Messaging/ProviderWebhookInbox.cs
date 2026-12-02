using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure.Messaging;

internal sealed class ProviderWebhookInbox(
    PaymentsDbContext dbContext,
    TimeProvider timeProvider) : IProviderWebhookInbox
{
    // Fixed namespace isolating provider webhook EventIds from RabbitMQ integration event EventIds.
    private static readonly byte[] WebhookNamespaceBytes =
        new Guid("6b5d8f20-4c9a-5d31-9e12-8a7f0c4b1e39").ToByteArray();

    private const string InsertSql = """
        INSERT INTO payments.inbox_messages (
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
            @CorrelationId,
            NULL,
            @TraceParent,
            @AggregateId,
            0,
            CAST(@Payload AS jsonb),
            @ProcessedAt,
            NULL)
        ON CONFLICT (event_id) DO NOTHING;
        """;

    public async Task<WebhookInboxAcquireOutcome> TryAcquireAsync(
        VerifiedProviderWebhook webhook,
        string rawPayload,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        ArgumentException.ThrowIfNullOrWhiteSpace(rawPayload);

        Guid deterministicEventId = ComputeDeterministicEventId(webhook.ProviderName, webhook.ProviderEventId);
        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        DbTransaction? transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();
        string eventType = $"payments.webhook.{webhook.ProviderName.Trim().ToLowerInvariant()}.{webhook.EventType.ToString().ToLowerInvariant()}";

        int rowsAffected = await connection.ExecuteAsync(new CommandDefinition(
            commandText: InsertSql,
            parameters: new
            {
                EventId = deterministicEventId,
                Type = eventType,
                OccurredAt = webhook.OccurredAtUtc.ToUniversalTime(),
                CorrelationId = webhook.ProviderEventId,
                TraceParent = Activity.Current?.Id,
                AggregateId = webhook.PaymentIntentId.ToString("D"),
                Payload = rawPayload,
                ProcessedAt = timeProvider.GetUtcNow(),
            },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return rowsAffected == 1
            ? WebhookInboxAcquireOutcome.Acquired
            : WebhookInboxAcquireOutcome.Duplicate;
    }

    internal static Guid ComputeDeterministicEventId(string providerName, string providerEventId)
    {
        string canonical = $"{providerName.Trim().ToLowerInvariant()}:{providerEventId.Trim()}";
        byte[] nameBytes = Encoding.UTF8.GetBytes(canonical);
        byte[] buffer = new byte[WebhookNamespaceBytes.Length + nameBytes.Length];
        Buffer.BlockCopy(WebhookNamespaceBytes, 0, buffer, 0, WebhookNamespaceBytes.Length);
        Buffer.BlockCopy(nameBytes, 0, buffer, WebhookNamespaceBytes.Length, nameBytes.Length);

        byte[] hash = SHA256.HashData(buffer);
        Span<byte> guidBytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(guidBytes);

        // RFC 9562 UUIDv8 (deterministic SHA-256) version & variant bits.
        guidBytes[6] = (byte)((guidBytes[6] & 0x0F) | 0x80);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3F) | 0x80);
        return new Guid(guidBytes);
    }
}
