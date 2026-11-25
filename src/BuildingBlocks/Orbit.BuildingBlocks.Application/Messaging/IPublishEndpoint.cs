namespace Orbit.BuildingBlocks.Application.Messaging;

/// <summary>
/// Transport-agnostic abstraction for publishing integration events without coupling callers to RabbitMQ.
/// </summary>
public interface IPublishEndpoint
{
    /// <summary>Wraps a typed event message into an <see cref="IntegrationEventEnvelope"/> and publishes it.</summary>
    Task PublishAsync<TMessage>(
        TMessage message,
        PublishContext context,
        CancellationToken cancellationToken)
        where TMessage : class;

    /// <summary>Publishes a pre-built <see cref="IntegrationEventEnvelope"/> (used by the transactional outbox worker).</summary>
    Task PublishEnvelopeAsync(
        IntegrationEventEnvelope envelope,
        string moduleName,
        string? routingKey = null,
        CancellationToken cancellationToken = default);
}
