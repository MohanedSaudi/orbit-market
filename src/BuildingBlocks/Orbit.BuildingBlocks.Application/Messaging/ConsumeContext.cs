namespace Orbit.BuildingBlocks.Application.Messaging;

/// <summary>
/// Transport-independent delivery metadata and deserialized payload passed to <see cref="IIntegrationEventHandler{TEvent}"/>.
/// Exposes <see cref="AggregateId"/> and <see cref="AggregateVersion"/> so module consumers can detect and ignore stale out-of-order events.
/// </summary>
public sealed record ConsumeContext<TEvent>(
    TEvent Message,
    Guid EventId,
    string EventType,
    int Version,
    DateTimeOffset OccurredAt,
    string AggregateId,
    long AggregateVersion,
    string? CorrelationId,
    string? CausationId,
    string? TraceParent,
    int Attempt,
    int RetryCount)
    where TEvent : class;
