using Microsoft.EntityFrameworkCore;

using Npgsql;

using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.BuildingBlocks.Infrastructure.Tests;

[Collection(PostgresTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class InboxUniqueConstraintTests(PostgresFixture fixture)
{
    [Fact]
    public async Task DuplicateEventId_RejectedByUniqueConstraint_AndMappedToConflict()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeProvider = new TestTimeProvider(new DateTimeOffset(2026, 11, 25, 13, 0, 0, TimeSpan.Zero));
        await EnsureModuleASchemaAsync(timeProvider, ct);

        var options = new DbContextOptionsBuilder<ModuleADbContext>()
            .UseNpgsql(fixture.AdminConnectionString)
            .Options;

        var duplicateEventId = StronglyTypedId.NewGuid(timeProvider);

        await using (var context1 = new ModuleADbContext(options, timeProvider))
        {
            context1.InboxMessages.Add(InboxMessage.Create(
                eventId: duplicateEventId,
                type: "Ordering.OrderPlaced.v1",
                version: 1,
                occurredAt: timeProvider.GetUtcNow(),
                correlationId: "corr-1",
                causationId: "cause-1",
                traceParent: "00-trace-span-01",
                aggregateId: "order-1",
                aggregateVersion: 1,
                payload: """{"orderId":"order-1"}""",
                timeProvider: timeProvider));

            await context1.SaveChangesAsync(ct);
        }

        await using var context2 = new ModuleADbContext(options, timeProvider);
        context2.InboxMessages.Add(InboxMessage.Create(
            eventId: duplicateEventId,
            type: "Ordering.OrderPlaced.v1",
            version: 1,
            occurredAt: timeProvider.GetUtcNow(),
            correlationId: "corr-1",
            causationId: "cause-1",
            traceParent: "00-trace-span-01",
            aggregateId: "order-1",
            aggregateVersion: 1,
            payload: """{"orderId":"order-1"}""",
            timeProvider: timeProvider));

        var updateException = await Assert.ThrowsAsync<DbUpdateException>(() => context2.SaveChangesAsync(ct));
        var postgresException = Assert.IsType<PostgresException>(updateException.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, postgresException.SqlState);

        var mapper = new ConcurrencyExceptionErrorMapper();
        var mappedError = mapper.TryMap(updateException);
        Assert.NotNull(mappedError);
        Assert.Equal(ErrorType.Conflict, mappedError.Type);
    }

    private async Task EnsureModuleASchemaAsync(TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        await using var adminConnection = await fixture.OpenAdminConnectionAsync(cancellationToken);
        await using (var schemaCmd = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS module_a;", adminConnection))
        {
            await schemaCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var checkCmd = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'module_a' AND table_name = 'samples')",
            adminConnection);
        if ((bool)(await checkCmd.ExecuteScalarAsync(cancellationToken))!)
        {
            return;
        }

        var options = new DbContextOptionsBuilder<ModuleADbContext>()
            .UseNpgsql(fixture.AdminConnectionString)
            .Options;
        await using var ctx = new ModuleADbContext(options, timeProvider);
        await TestSchemaBootstrapper.EnsureSchemaCreatedAsync(ctx, fixture.AdminConnectionString, cancellationToken);
    }
}
