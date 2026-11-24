namespace Orbit.BuildingBlocks.Domain.Tests;

public sealed class AggregateRootTests
{
    [Fact]
    public void AggregateRoot_RaiseReadClearDomainEvents_WorksAsExpected()
    {
        SteppingTimeProvider clock = new(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero), TimeSpan.FromMilliseconds(5));
        SampleOrderId id = SampleOrderId.New(clock);
        SampleOrder aggregate = new(id);

        Assert.Empty(aggregate.DomainEvents);

        aggregate.MarkPlaced(clock);
        aggregate.MarkPlaced(clock);

        Assert.Equal(2, aggregate.DomainEvents.Count);
        SampleOrderPlaced firstEvent = Assert.IsType<SampleOrderPlaced>(aggregate.DomainEvents.First());
        Assert.Equal(id, firstEvent.OrderId);
        Assert.NotEqual(Guid.Empty, firstEvent.EventId);

        aggregate.ClearDomainEvents();
        Assert.Empty(aggregate.DomainEvents);
    }

    [Fact]
    public void EntityEquality_ComparesByIdAndConcreteType()
    {
        Guid sharedGuid = StronglyTypedId.NewGuid();
        SampleOrder orderA = new(SampleOrderId.From(sharedGuid));
        SampleOrder orderB = new(SampleOrderId.From(sharedGuid));
        SampleOrder orderDifferent = new(SampleOrderId.New());
        SampleStore storeWithSameGuid = new(SampleStoreId.From(sharedGuid));

        Assert.Equal(orderA, orderB);
        Assert.True(orderA.Equals(orderA));
        Assert.True(orderA == orderB);
        Assert.False(orderA != orderB);
        Assert.Equal(orderA.GetHashCode(), orderB.GetHashCode());

        Assert.NotEqual(orderA, orderDifferent);
        Assert.True(orderA != orderDifferent);
        Assert.False(orderA.Equals(storeWithSameGuid));
        Assert.False(orderA.Equals((SampleOrder?)null));
        Assert.False(orderA.Equals((object?)null));

        SampleOrder? nullOrder = null;
        Assert.True(nullOrder == (SampleOrder?)null);
        Assert.False(nullOrder == orderA);

        SampleOrder materialized = SampleOrder.CreateForMaterialization();
        Assert.Empty(materialized.DomainEvents);
    }

    [Fact]
    public void StronglyTypedId_SequentialGuidV7_SortsMonotonicallyByCreationTime()
    {
        SteppingTimeProvider clock = new(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero), TimeSpan.FromMilliseconds(1));
        List<SampleOrderId> generated = [];

        for (int i = 0; i < 50; i++)
        {
            generated.Add(SampleOrderId.New(clock));
        }

        List<SampleOrderId> sorted = [.. generated.Order()];

        Assert.Equal(generated, sorted);
        for (int i = 1; i < generated.Count; i++)
        {
            Assert.True(generated[i - 1] < generated[i]);
            Assert.True(generated[i - 1] <= generated[i]);
            Assert.True(generated[i] > generated[i - 1]);
            Assert.True(generated[i] >= generated[i - 1]);
            Assert.Equal(7, generated[i].Value.Version);
        }
    }

    [Fact]
    public void StronglyTypedId_EmptyGuidAndCrossTypeComparison_ThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() => SampleOrderId.From(Guid.Empty));

        SampleOrderId orderId = SampleOrderId.New();
        SampleStoreId storeId = SampleStoreId.New();

        Assert.Equal(orderId.Value.ToString(), orderId.ToString());
        Assert.True(orderId.CompareTo(null) > 0);
        Assert.Throws<ArgumentException>(() => orderId.CompareTo(storeId));
    }

    private sealed record SampleOrderId : StronglyTypedId
    {
        private SampleOrderId(Guid value)
            : base(value)
        {
        }

        public static SampleOrderId New(TimeProvider? timeProvider = null) =>
            new(NewGuid(timeProvider ?? TimeProvider.System));

        public static SampleOrderId From(Guid value) => new(value);
    }

    private sealed record SampleStoreId : StronglyTypedId
    {
        private SampleStoreId(Guid value)
            : base(value)
        {
        }

        public static SampleStoreId New(TimeProvider? timeProvider = null) =>
            new(NewGuid(timeProvider ?? TimeProvider.System));

        public static SampleStoreId From(Guid value) => new(value);
    }

    private sealed record SampleOrderPlaced(SampleOrderId OrderId, TimeProvider Clock)
        : DomainEvent(Clock);

    private sealed class SampleOrder : AggregateRoot<SampleOrderId>
    {
        public SampleOrder(SampleOrderId id)
            : base(id)
        {
        }

        private SampleOrder()
        {
        }

        public static SampleOrder CreateForMaterialization() => new();

        public void MarkPlaced(TimeProvider timeProvider) =>
            RaiseDomainEvent(new SampleOrderPlaced(Id, timeProvider));
    }

    private sealed class SampleStore(SampleStoreId id) : Entity<SampleStoreId>(id);

    private sealed class SteppingTimeProvider(DateTimeOffset start, TimeSpan step) : TimeProvider
    {
        private DateTimeOffset _current = start;

        public override DateTimeOffset GetUtcNow()
        {
            DateTimeOffset value = _current;
            _current = _current.Add(step);
            return value;
        }
    }
}
