using System.Diagnostics;
using System.Text.Json;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Application.Abstractions;

namespace Orbit.Modules.Catalog.Infrastructure.Persistence;

internal sealed class CatalogOutbox(
    CatalogDbContext dbContext,
    IOutboxContext? outboxContext = null) : ICatalogOutbox
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task EnqueueAsync<TEvent>(
        Guid eventId,
        string eventType,
        int version,
        DateTimeOffset occurredAt,
        string aggregateId,
        long aggregateVersion,
        TEvent payload,
        CancellationToken cancellationToken)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(payload);

        string serializedPayload = JsonSerializer.Serialize(payload, payload.GetType(), SerializerOptions);
        OutboxMessage message = OutboxMessage.Create(
            eventId: eventId,
            type: eventType,
            version: version,
            occurredAt: occurredAt,
            correlationId: outboxContext?.CorrelationId,
            causationId: outboxContext?.CausationId,
            traceParent: outboxContext?.TraceParent ?? Activity.Current?.Id,
            aggregateId: aggregateId,
            aggregateVersion: aggregateVersion,
            payload: serializedPayload);

        await dbContext.OutboxMessages.AddAsync(message, cancellationToken).ConfigureAwait(false);
    }
}
