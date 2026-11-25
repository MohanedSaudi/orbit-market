namespace Orbit.BuildingBlocks.Domain;

/// <summary>Non-generic view over an aggregate root's pending domain events for persistence infrastructure.</summary>
public interface IHasDomainEvents
{
    string AggregateId { get; }

    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }

    void ClearDomainEvents();
}
