using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Exceptions;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.BuildingBlocks.Infrastructure.Tests;

public sealed class PersistenceUnitTests
{
    [Fact]
    public void OutboxMessage_CreateAndStateTransitions_NormalizeTimestampsWithTimeProvider()
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 11, 25, 14, 0, 0, TimeSpan.Zero));
        var eventId = StronglyTypedId.NewGuid(clock);
        var cairoOccurredAt = new DateTimeOffset(2026, 11, 25, 16, 0, 0, TimeSpan.FromHours(2));

        var message = OutboxMessage.Create(
            eventId: eventId,
            type: "ordering.order-placed",
            version: 1,
            occurredAt: cairoOccurredAt,
            correlationId: "corr-1",
            causationId: "cause-1",
            traceParent: "00-abc-def-01",
            aggregateId: "order-123",
            aggregateVersion: 42,
            payload: """{"total":100}""");

        Assert.Equal(TimeSpan.Zero, message.OccurredAt.Offset);
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 14, 0, 0, TimeSpan.Zero), message.OccurredAt);
        Assert.Equal(0, message.AttemptCount);
        Assert.Null(message.NextAttemptAt);
        Assert.Null(message.QuarantinedAt);
        Assert.Null(message.ProcessedAt);
        Assert.Null(message.Error);

        var nextAttemptCairo = new DateTimeOffset(2026, 11, 25, 16, 0, 5, TimeSpan.FromHours(2));
        message.ScheduleRetry("Unroutable message", nextAttemptCairo);
        Assert.Equal(1, message.AttemptCount);
        Assert.Equal("Unroutable message", message.Error);
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 14, 0, 5, TimeSpan.Zero), message.NextAttemptAt);
        Assert.Equal(TimeSpan.Zero, message.NextAttemptAt!.Value.Offset);
        Assert.Null(message.QuarantinedAt);

        clock.Advance(TimeSpan.FromSeconds(10));
        message.Quarantine("Max attempts exceeded", clock);
        Assert.Equal(2, message.AttemptCount);
        Assert.Equal("Max attempts exceeded", message.Error);
        Assert.Null(message.NextAttemptAt);
        Assert.Equal(clock.GetUtcNow(), message.QuarantinedAt);

        clock.Advance(TimeSpan.FromSeconds(10));
        message.MarkProcessed(clock);
        Assert.Equal(clock.GetUtcNow(), message.ProcessedAt);
        Assert.Null(message.Error);
        Assert.Null(message.NextAttemptAt);
    }

    [Theory]
    [InlineData("Orbit.Modules.Ordering.Domain.OrderPlaced")]
    [InlineData("Ordering.OrderPlaced")]
    [InlineData("System.String, System.Private.CoreLib")]
    [InlineData("ordering")]
    public void OutboxMessage_Create_RejectsClrOrNonStableEventTypeNames(string invalidType)
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 11, 25, 14, 0, 0, TimeSpan.Zero));

        Assert.Throws<ArgumentException>(() => OutboxMessage.Create(
            eventId: StronglyTypedId.NewGuid(clock),
            type: invalidType,
            version: 1,
            occurredAt: clock.GetUtcNow(),
            correlationId: null,
            causationId: null,
            traceParent: null,
            aggregateId: "order-1",
            aggregateVersion: 1,
            payload: "{}"));
    }

    [Fact]
    public void OutboxEventMapper_MapsStableContracts_IgnoresInternal_AndFailsFastOnUnmapped()
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 11, 25, 14, 0, 0, TimeSpan.Zero));
        var mapper = new OutboxEventMapper()
            .Map<SampleAggregateCreated>(
                "module-a.sample-aggregate-created",
                e => new SampleAggregateCreatedContract(e.AggregateKey, e.Name))
            .Map<SampleAggregateRenamed>(
                "module-a.sample-aggregate-renamed",
                e => new SampleAggregateRenamedContract(e.AggregateKey, e.NewName),
                version: 2)
            .Ignore<SampleAggregateInternalNoteRecorded>();

        var created = new SampleAggregateCreated(StronglyTypedId.NewGuid(clock), clock.GetUtcNow(), Guid.CreateVersion7(), "Alpha");
        var renamed = new SampleAggregateRenamed(StronglyTypedId.NewGuid(clock), clock.GetUtcNow(), Guid.CreateVersion7(), "Beta");
        var internalNote = new SampleAggregateInternalNoteRecorded(StronglyTypedId.NewGuid(clock), clock.GetUtcNow(), "Internal");
        var unmapped = new UnmappedSampleDomainEvent(StronglyTypedId.NewGuid(clock), clock.GetUtcNow());

        OutboxEventDescriptor? createdDescriptor = mapper.Map(created);
        Assert.NotNull(createdDescriptor);
        Assert.Equal("module-a.sample-aggregate-created", createdDescriptor.EventType);
        Assert.Equal(1, createdDescriptor.Version);
        var createdPayload = Assert.IsType<SampleAggregateCreatedContract>(createdDescriptor.Payload);
        Assert.Equal("Alpha", createdPayload.Name);

        OutboxEventDescriptor? renamedDescriptor = mapper.Map(renamed);
        Assert.NotNull(renamedDescriptor);
        Assert.Equal("module-a.sample-aggregate-renamed", renamedDescriptor.EventType);
        Assert.Equal(2, renamedDescriptor.Version);

        Assert.Null(mapper.Map(internalNote));
        Assert.Throws<InvalidOperationException>(() => mapper.Map(unmapped));
    }

    [Fact]
    public void OutboxEventMapper_RejectsClrTypeNamesAndDuplicateRegistrations()
    {
        var mapper = new OutboxEventMapper();

        Assert.Throws<ArgumentException>(() => mapper.Map<SampleAggregateCreated>(
            typeof(SampleAggregateCreated).FullName!,
            e => new SampleAggregateCreatedContract(e.AggregateKey, e.Name)));

        mapper.Map<SampleAggregateCreated>(
            "module-a.sample-aggregate-created",
            e => new SampleAggregateCreatedContract(e.AggregateKey, e.Name));

        Assert.Throws<InvalidOperationException>(() => mapper.Map<SampleAggregateCreated>(
            "module-a.sample-aggregate-created-v2",
            e => new SampleAggregateCreatedContract(e.AggregateKey, e.Name)));

        Assert.Throws<InvalidOperationException>(() => mapper.Ignore<SampleAggregateCreated>());
    }

    [Fact]
    public void InboxMessage_CreateAndMarkFailed_UseTimeProvider()
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 11, 25, 14, 30, 0, TimeSpan.Zero));
        var eventId = StronglyTypedId.NewGuid(clock);

        var message = InboxMessage.Create(
            eventId: eventId,
            type: "Payments.PaymentCaptured",
            version: 1,
            occurredAt: clock.GetUtcNow(),
            correlationId: null,
            causationId: null,
            traceParent: null,
            aggregateId: "pay-1",
            aggregateVersion: 1,
            payload: """{"amount":500}""",
            timeProvider: clock);

        Assert.Equal(clock.GetUtcNow(), message.ProcessedAt);

        message.MarkFailed("Handler failed");
        Assert.Equal("Handler failed", message.Error);

        clock.Advance(TimeSpan.FromMinutes(1));
        message.MarkProcessed(clock);
        Assert.Equal(clock.GetUtcNow(), message.ProcessedAt);
        Assert.Null(message.Error);
    }

    [Fact]
    public void ConcurrencyExceptionErrorMapper_MapsConcurrencyException_AndIgnoresOtherExceptions()
    {
        var mapper = new ConcurrencyExceptionErrorMapper();

        var conflict = mapper.TryMap(new DbUpdateConcurrencyException("stale row"));
        var unrelated = mapper.TryMap(new InvalidOperationException("other fault"));

        Assert.NotNull(conflict);
        Assert.Equal(ErrorType.Conflict, conflict.Type);
        Assert.Equal(PersistenceErrors.ConcurrencyConflict.Code, conflict.Code);
        Assert.Null(unrelated);
    }

    [Fact]
    public void AddOrbitPersistence_RegistersConcurrencyMapperAndTimeProvider()
    {
        var services = new ServiceCollection();
        services.AddOrbitPersistence();

        using var provider = services.BuildServiceProvider();
        var mappers = provider.GetServices<IExceptionErrorMapper>().ToList();
        var timeProvider = provider.GetService<TimeProvider>();

        Assert.Contains(mappers, m => m is ConcurrencyExceptionErrorMapper);
        Assert.NotNull(timeProvider);
    }

    [Theory]
    [InlineData("ordering")]
    [InlineData("module_a_1")]
    public void ModuleRoleProvisioner_AcceptsValidIdentifiers(string validIdentifier)
    {
        var exception = Record.Exception(() => ModuleRoleProvisioner.ValidateIdentifier(validIdentifier, "id"));
        Assert.Null(exception);
    }
}
