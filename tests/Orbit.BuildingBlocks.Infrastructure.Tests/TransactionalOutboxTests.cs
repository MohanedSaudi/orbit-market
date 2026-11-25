using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.BuildingBlocks.Infrastructure.Tests;

[Collection(PostgresTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class TransactionalOutboxTests(PostgresFixture fixture)
{
    [Fact]
    public async Task UnitOfWorkCommit_PersistsAggregateAndOutboxRow_AtomicallyInOneTransaction()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeProvider = new TestTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        await EnsureModuleASchemaAsync(timeProvider, ct);

        var outboxContext = new TestOutboxContext
        {
            CorrelationId = "corr-12345",
            CausationId = "cause-67890",
            TraceParent = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
        };

        var options = new DbContextOptionsBuilder<ModuleADbContext>()
            .UseNpgsql(fixture.AdminConnectionString)
            .Options;

        var aggregate = SampleAggregate.Create("Atomic Order Item", timeProvider);
        var expectedEvent = Assert.Single(aggregate.DomainEvents);

        await using (var context = new ModuleADbContext(options, timeProvider, outboxContext))
        {
            var unitOfWork = new EfUnitOfWork<ModuleADbContext>(context);
            await using var transaction = await unitOfWork.BeginTransactionAsync(ct);

            context.Samples.Add(aggregate);
            await transaction.CommitAsync(ct);

            Assert.Empty(aggregate.DomainEvents);
        }

        await using var verifyContext = new ModuleADbContext(options, timeProvider);
        var savedAggregate = await verifyContext.Samples.SingleOrDefaultAsync(x => x.Id == aggregate.Id, ct);
        var outboxRow = await verifyContext.OutboxMessages.SingleOrDefaultAsync(x => x.EventId == expectedEvent.EventId, ct);

        Assert.NotNull(savedAggregate);
        Assert.NotNull(outboxRow);
        Assert.Equal(expectedEvent.EventId, outboxRow.EventId);
        Assert.Equal(typeof(SampleAggregateCreated).FullName, outboxRow.Type);
        Assert.Equal(1, outboxRow.Version);
        Assert.Equal(expectedEvent.OccurredAt, outboxRow.OccurredAt);
        Assert.Equal("corr-12345", outboxRow.CorrelationId);
        Assert.Equal("cause-67890", outboxRow.CausationId);
        Assert.Equal(outboxContext.TraceParent, outboxRow.TraceParent);
        Assert.Equal(aggregate.Id.ToString(), outboxRow.AggregateId);
        Assert.Null(outboxRow.ProcessedAt);
        Assert.Null(outboxRow.Error);

        using var payloadDoc = JsonDocument.Parse(outboxRow.Payload);
        Assert.Equal("Atomic Order Item", payloadDoc.RootElement.GetProperty("Name").GetString());
    }

    [Fact]
    public async Task UnitOfWorkRollback_WhenDisposedWithoutCommit_LeavesNoAggregateAndNoOutboxRow()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeProvider = new TestTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 5, 0, TimeSpan.Zero));
        await EnsureModuleASchemaAsync(timeProvider, ct);

        var options = new DbContextOptionsBuilder<ModuleADbContext>()
            .UseNpgsql(fixture.AdminConnectionString)
            .Options;

        var aggregate = SampleAggregate.Create("Rolled Back Item", timeProvider);
        var expectedEvent = Assert.Single(aggregate.DomainEvents);

        await using (var context = new ModuleADbContext(options, timeProvider))
        {
            var unitOfWork = new EfUnitOfWork<ModuleADbContext>(context);
            await using var transaction = await unitOfWork.BeginTransactionAsync(ct);

            context.Samples.Add(aggregate);
            await context.SaveChangesAsync(ct);
            // Intentionally dispose without calling transaction.CommitAsync(ct).
        }

        await using var verifyContext = new ModuleADbContext(options, timeProvider);
        var savedAggregate = await verifyContext.Samples.SingleOrDefaultAsync(x => x.Id == aggregate.Id, ct);
        var outboxRow = await verifyContext.OutboxMessages.SingleOrDefaultAsync(x => x.EventId == expectedEvent.EventId, ct);

        Assert.Null(savedAggregate);
        Assert.Null(outboxRow);
    }

    [Fact]
    public async Task SaveChangesFailure_LeavesNoOutboxRow_AndPreservesInMemoryDomainEvents()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeProvider = new TestTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 10, 0, TimeSpan.Zero));
        await EnsureModuleASchemaAsync(timeProvider, ct);

        var options = new DbContextOptionsBuilder<ModuleADbContext>()
            .UseNpgsql(fixture.AdminConnectionString)
            .Options;

        var seed = SampleAggregate.Create("Seeded For Conflict", timeProvider);
        await using (var seedContext = new ModuleADbContext(options, timeProvider))
        {
            seedContext.Samples.Add(seed);
            await seedContext.SaveChangesAsync(ct);
        }

        await using var context1 = new ModuleADbContext(options, timeProvider);
        await using var context2 = new ModuleADbContext(options, timeProvider);

        var winner = await context1.Samples.SingleAsync(x => x.Id == seed.Id, ct);
        var loser = await context2.Samples.SingleAsync(x => x.Id == seed.Id, ct);

        winner.Rename("Winner", timeProvider.GetUtcNow(), timeProvider);
        await context1.SaveChangesAsync(ct);

        loser.Rename("Loser", timeProvider.GetUtcNow(), timeProvider);
        var loserEvent = Assert.Single(loser.DomainEvents);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => context2.SaveChangesAsync(ct));

        Assert.Single(loser.DomainEvents);

        await using var verifyContext = new ModuleADbContext(options, timeProvider);
        var loserOutboxRow = await verifyContext.OutboxMessages.SingleOrDefaultAsync(x => x.EventId == loserEvent.EventId, ct);
        Assert.Null(loserOutboxRow);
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
