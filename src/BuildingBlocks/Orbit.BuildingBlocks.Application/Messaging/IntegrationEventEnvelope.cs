using System.Text.Json.Serialization;

namespace Orbit.BuildingBlocks.Application.Messaging;

/// <summary>
/// Canonical integration event envelope (spec 03-events.md §1.1) transported across RabbitMQ.
/// </summary>
public sealed record IntegrationEventEnvelope
{
    [JsonConstructor]
    private IntegrationEventEnvelope(
        Guid eventId,
        string type,
        int version,
        DateTimeOffset occurredAt,
        string? correlationId,
        string? causationId,
        string? traceParent,
        string aggregateId,
        long aggregateVersion,
        string payload)
    {
        EventId = eventId;
        Type = type;
        Version = version;
        OccurredAt = occurredAt;
        CorrelationId = correlationId;
        CausationId = causationId;
        TraceParent = traceParent;
        AggregateId = aggregateId;
        AggregateVersion = aggregateVersion;
        Payload = payload;
    }

    public Guid EventId { get; }

    public string Type { get; }

    public int Version { get; }

    public DateTimeOffset OccurredAt { get; }

    public string? CorrelationId { get; }

    public string? CausationId { get; }

    public string? TraceParent { get; }

    public string AggregateId { get; }

    public long AggregateVersion { get; }

    public string Payload { get; }

    public static IntegrationEventEnvelope Create(
        Guid eventId,
        string type,
        int version,
        DateTimeOffset occurredAt,
        string? correlationId,
        string? causationId,
        string? traceParent,
        string aggregateId,
        long aggregateVersion,
        string payload)
    {
        if (eventId == Guid.Empty)
        {
            throw new ArgumentException("Event id cannot be empty.", nameof(eventId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(aggregateId);
        ArgumentOutOfRangeException.ThrowIfNegative(aggregateVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        return new IntegrationEventEnvelope(
            eventId: eventId,
            type: type.Trim(),
            version: version,
            occurredAt: occurredAt.ToUniversalTime(),
            correlationId: NormalizeOptional(correlationId),
            causationId: NormalizeOptional(causationId),
            traceParent: NormalizeOptional(traceParent),
            aggregateId: aggregateId.Trim(),
            aggregateVersion: aggregateVersion,
            payload: payload);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
