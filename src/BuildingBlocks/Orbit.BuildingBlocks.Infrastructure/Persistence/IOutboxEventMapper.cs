using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence;

/// <summary>
/// Stable Contracts integration event descriptor produced from an in-process domain event
/// for transactional outbox staging.
/// </summary>
public sealed record OutboxEventDescriptor
{
    private OutboxEventDescriptor(string eventType, int version, object payload)
    {
        EventType = eventType;
        Version = version;
        Payload = payload;
    }

    public string EventType { get; }

    public int Version { get; }

    public object Payload { get; }

    public static OutboxEventDescriptor Create(string eventType, object payload, int version = 1)
    {
        string normalizedType = IntegrationEventTypeRegistry.ValidateEventTypeName(eventType);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);

        return new OutboxEventDescriptor(normalizedType, version, payload);
    }
}

/// <summary>
/// Maps module domain events to stable Contracts integration event descriptors for transactional outbox staging.
/// Returning <c>null</c> marks a domain event as internal-only (cleared after commit without writing an outbox row).
/// </summary>
public interface IOutboxEventMapper
{
    OutboxEventDescriptor? Map(IDomainEvent domainEvent);
}

/// <summary>
/// Explicit, fail-fast domain-to-Contracts outbox mapper. Every domain event raised during
/// <see cref="ModuleDbContextBase.SaveChangesAsync"/> must either be mapped to a stable Contracts
/// event name or explicitly ignored via <see cref="Ignore{TDomainEvent}"/>.
/// </summary>
public sealed class OutboxEventMapper : IOutboxEventMapper
{
    private readonly Dictionary<Type, Func<IDomainEvent, OutboxEventDescriptor>> _mappings = [];
    private readonly HashSet<Type> _ignored = [];

    public OutboxEventMapper Map<TDomainEvent>(
        string eventType,
        Func<TDomainEvent, object> payloadFactory,
        int? version = null)
        where TDomainEvent : class, IDomainEvent
    {
        string normalizedType = IntegrationEventTypeRegistry.ValidateEventTypeName(eventType);
        ArgumentNullException.ThrowIfNull(payloadFactory);
        if (version.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(version.Value, 1, nameof(version));
        }

        Type domainEventType = typeof(TDomainEvent);
        EnsureNotAlreadyRegistered(domainEventType);

        _mappings.Add(
            domainEventType,
            domainEvent =>
            {
                var typed = (TDomainEvent)domainEvent;
                object payload = payloadFactory(typed)
                    ?? throw new InvalidOperationException(
                        $"Outbox payload factory for domain event '{domainEventType.Name}' returned null.");
                int resolvedVersion = version ?? typed.Version;
                return OutboxEventDescriptor.Create(normalizedType, payload, resolvedVersion);
            });

        return this;
    }

    public OutboxEventMapper Ignore<TDomainEvent>()
        where TDomainEvent : class, IDomainEvent
    {
        Type domainEventType = typeof(TDomainEvent);
        EnsureNotAlreadyRegistered(domainEventType);
        _ignored.Add(domainEventType);
        return this;
    }

    public OutboxEventDescriptor? Map(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        Type domainEventType = domainEvent.GetType();
        if (_mappings.TryGetValue(domainEventType, out Func<IDomainEvent, OutboxEventDescriptor>? factory))
        {
            return factory(domainEvent);
        }

        if (_ignored.Contains(domainEventType))
        {
            return null;
        }

        throw new InvalidOperationException(
            $"Domain event '{domainEventType.Name}' is not registered in {nameof(OutboxEventMapper)}. " +
            "Map it to a stable Contracts integration event name or explicitly mark it internal with Ignore<T>().");
    }

    private void EnsureNotAlreadyRegistered(Type domainEventType)
    {
        if (_mappings.ContainsKey(domainEventType) || _ignored.Contains(domainEventType))
        {
            throw new InvalidOperationException(
                $"Domain event '{domainEventType.Name}' is already registered in {nameof(OutboxEventMapper)}.");
        }
    }
}
