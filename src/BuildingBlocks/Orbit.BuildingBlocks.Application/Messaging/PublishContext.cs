namespace Orbit.BuildingBlocks.Application.Messaging;

/// <summary>
/// Metadata describing how an integration event should be wrapped and routed when published via <see cref="IPublishEndpoint"/>.
/// </summary>
public sealed record PublishContext(
    string Module,
    string AggregateId,
    long AggregateVersion = 0,
    string? EventType = null,
    int Version = 1,
    string? RoutingKey = null,
    Guid? EventId = null,
    DateTimeOffset? OccurredAt = null,
    string? CorrelationId = null,
    string? CausationId = null,
    string? TraceParent = null);
