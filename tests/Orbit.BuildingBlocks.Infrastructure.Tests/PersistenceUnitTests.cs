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
            type: "Ordering.OrderPlaced",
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
        Assert.Null(message.ProcessedAt);
        Assert.Null(message.Error);

        message.MarkFailed("Broker unavailable");
        Assert.Equal("Broker unavailable", message.Error);

        clock.Advance(TimeSpan.FromSeconds(10));
        message.MarkProcessed(clock);
        Assert.Equal(clock.GetUtcNow(), message.ProcessedAt);
        Assert.Null(message.Error);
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
