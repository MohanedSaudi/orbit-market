using Microsoft.EntityFrameworkCore;

using Npgsql;

using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.BuildingBlocks.Infrastructure.Tests;

[Collection(PostgresTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class XminConcurrencyTests(PostgresFixture fixture)
{
    [Fact]
    public async Task StaleUpdate_WithXminToken_ThrowsConcurrencyException_AndMapsToConflictError()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeProvider = new TestTimeProvider(new DateTimeOffset(2026, 11, 25, 11, 0, 0, TimeSpan.Zero));
        await EnsureModuleASchemaAsync(timeProvider, ct);

        var options = new DbContextOptionsBuilder<ModuleADbContext>()
            .UseNpgsql(fixture.AdminConnectionString)
            .Options;

        var original = SampleAggregate.Create("Initial Title", timeProvider);
        await using (var seedContext = new ModuleADbContext(options, timeProvider))
        {
            seedContext.Samples.Add(original);
            await seedContext.SaveChangesAsync(ct);
        }

        await using var context1 = new ModuleADbContext(options, timeProvider);
        await using var context2 = new ModuleADbContext(options, timeProvider);

        var entity1 = await context1.Samples.SingleAsync(x => x.Id == original.Id, ct);
        var entity2 = await context2.Samples.SingleAsync(x => x.Id == original.Id, ct);

        timeProvider.Advance(TimeSpan.FromSeconds(5));
        entity1.Rename("Winner Update", new DateTimeOffset(2026, 11, 25, 13, 0, 5, TimeSpan.FromHours(2)), timeProvider);
        await context1.SaveChangesAsync(ct);

        timeProvider.Advance(TimeSpan.FromSeconds(5));
        entity2.Rename("Stale Update", timeProvider.GetUtcNow(), timeProvider);

        var concurrencyException = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            context2.SaveChangesAsync(ct));

        var mapper = new ConcurrencyExceptionErrorMapper();
        var mappedError = mapper.TryMap(concurrencyException);

        Assert.NotNull(mappedError);
        Assert.Equal(ErrorType.Conflict, mappedError.Type);
        Assert.Equal(PersistenceErrors.ConcurrencyConflict.Code, mappedError.Code);

        await using var verifyContext = new ModuleADbContext(options, timeProvider);
        var persisted = await verifyContext.Samples.SingleAsync(x => x.Id == original.Id, ct);
        Assert.Equal("Winner Update", persisted.Name);
        Assert.Equal(TimeSpan.Zero, persisted.UpdatedAt.Offset);
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 11, 0, 5, TimeSpan.Zero), persisted.UpdatedAt);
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
