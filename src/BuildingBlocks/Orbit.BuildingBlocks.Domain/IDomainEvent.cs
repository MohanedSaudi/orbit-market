namespace Orbit.BuildingBlocks.Domain;

public interface IDomainEvent
{
    Guid EventId { get; }

    DateTimeOffset OccurredAt { get; }

    int Version => 1;
}

public abstract record DomainEvent(Guid EventId, DateTimeOffset OccurredAt) : IDomainEvent
{
    protected DomainEvent(TimeProvider timeProvider)
        : this(
            StronglyTypedId.NewGuid(timeProvider ?? throw new ArgumentNullException(nameof(timeProvider))),
            timeProvider.GetUtcNow())
    {
    }

    public virtual int Version => 1;
}
