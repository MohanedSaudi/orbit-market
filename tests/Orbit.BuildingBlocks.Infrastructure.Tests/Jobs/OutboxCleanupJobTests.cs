using Dapper;

using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Worker.Jobs;
using Orbit.Worker.Outbox;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Jobs;

[Collection(PostgresTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class OutboxCleanupJobTests(PostgresFixture postgres)
{
    [Fact]
    public async Task CleanupAsync_DeletesOnlyProcessedRowsOlderThan7Days_PreservingUnprocessedAndRecentRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"outbox_cln_{suffix}";
        await CreateOutboxSchemaAsync(schema, ct);

        var now = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new TestTimeProvider(now);

        Guid oldProcessed1 = await InsertRowAsync(schema, occurredAt: now.AddDays(-10), processedAt: now.AddDays(-8), ct);
        Guid oldProcessed2 = await InsertRowAsync(schema, occurredAt: now.AddDays(-8), processedAt: now.AddDays(-7).AddSeconds(-1), ct);
        Guid exactBoundary = await InsertRowAsync(schema, occurredAt: now.AddDays(-8), processedAt: now.AddDays(-7), ct);
        Guid recentProcessed = await InsertRowAsync(schema, occurredAt: now.AddDays(-2), processedAt: now.AddDays(-1), ct);
        Guid unprocessedOld = await InsertRowAsync(schema, occurredAt: now.AddDays(-30), processedAt: null, ct);
        Guid quarantinedOld = await InsertRowAsync(schema, occurredAt: now.AddDays(-30), processedAt: null, ct, quarantinedAt: now.AddDays(-29));

        await using var dataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var connectionFactory = new NpgsqlConnectionFactory(dataSource);
        var registration = new OutboxSchemaRegistration($"mod_{suffix}", schema, connectionFactory);

        var job = new OutboxCleanupJob(
            [registration],
            new OutboxCleanupOptions
            {
                RetentionPeriod = TimeSpan.FromDays(7),
                ChunkSize = 100,
                MaxChunksPerRun = 10
            },
            timeProvider,
            NullLogger<OutboxCleanupJob>.Instance);

        OutboxCleanupResult result = await job.CleanupAsync(ct);

        Assert.Equal(2, result.TotalDeleted);
        Assert.Equal(2, result.DeletedBySchema[schema]);

        HashSet<Guid> remainingIds = await GetRemainingEventIdsAsync(schema, ct);
        Assert.DoesNotContain(oldProcessed1, remainingIds);
        Assert.DoesNotContain(oldProcessed2, remainingIds);
        Assert.Contains(exactBoundary, remainingIds);
        Assert.Contains(recentProcessed, remainingIds);
        Assert.Contains(unprocessedOld, remainingIds);
        Assert.Contains(quarantinedOld, remainingIds);
    }

    [Fact]
    public async Task CleanupAsync_RespectsChunkSizeAndMaxChunksPerRun_AcrossMultipleRegisteredSchemas()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schemaA = $"outbox_ca_{suffix}";
        string schemaB = $"outbox_cb_{suffix}";
        await CreateOutboxSchemaAsync(schemaA, ct);
        await CreateOutboxSchemaAsync(schemaB, ct);

        var now = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new TestTimeProvider(now);

        for (int i = 0; i < 7; i++)
        {
            await InsertRowAsync(schemaA, occurredAt: now.AddDays(-15), processedAt: now.AddDays(-10).AddMinutes(i), ct);
        }

        for (int i = 0; i < 4; i++)
        {
            await InsertRowAsync(schemaB, occurredAt: now.AddDays(-15), processedAt: now.AddDays(-10).AddMinutes(i), ct);
        }

        await using var dataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var connectionFactory = new NpgsqlConnectionFactory(dataSource);
        var regA = new OutboxSchemaRegistration($"moda_{suffix}", schemaA, connectionFactory);
        var regB = new OutboxSchemaRegistration($"modb_{suffix}", schemaB, connectionFactory);

        var job = new OutboxCleanupJob(
            [regA, regB],
            new OutboxCleanupOptions
            {
                RetentionPeriod = TimeSpan.FromDays(7),
                ChunkSize = 2,
                MaxChunksPerRun = 2
            },
            timeProvider,
            NullLogger<OutboxCleanupJob>.Instance);

        OutboxCleanupResult firstRun = await job.CleanupAsync(ct);

        Assert.Equal(4, firstRun.DeletedBySchema[schemaA]);
        Assert.Equal(4, firstRun.DeletedBySchema[schemaB]);
        Assert.Equal(8, firstRun.TotalDeleted);
        Assert.Equal(4, firstRun.ChunksExecuted);
        Assert.Equal(3, (await GetRemainingEventIdsAsync(schemaA, ct)).Count);
        Assert.Empty(await GetRemainingEventIdsAsync(schemaB, ct));

        OutboxCleanupResult secondRun = await job.CleanupAsync(ct);
        Assert.Equal(3, secondRun.TotalDeleted);
        Assert.Empty(await GetRemainingEventIdsAsync(schemaA, ct));
    }

    [Fact]
    public async Task CleanupAsync_UnderConcurrentWorkers_DeletesDisjointRowsWithoutDeadlockUsingSkipLocked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"outbox_cc_{suffix}";
        await CreateOutboxSchemaAsync(schema, ct);

        var now = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new TestTimeProvider(now);

        for (int i = 0; i < 30; i++)
        {
            await InsertRowAsync(schema, occurredAt: now.AddDays(-12), processedAt: now.AddDays(-9).AddSeconds(i), ct);
        }

        await using var dataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var connectionFactory = new NpgsqlConnectionFactory(dataSource);
        var registration = new OutboxSchemaRegistration($"modc_{suffix}", schema, connectionFactory);
        var options = new OutboxCleanupOptions
        {
            RetentionPeriod = TimeSpan.FromDays(7),
            ChunkSize = 5,
            MaxChunksPerRun = 20
        };

        var job1 = new OutboxCleanupJob([registration], options, timeProvider, NullLogger<OutboxCleanupJob>.Instance);
        var job2 = new OutboxCleanupJob([registration], options, timeProvider, NullLogger<OutboxCleanupJob>.Instance);

        OutboxCleanupResult[] results = await Task.WhenAll(job1.CleanupAsync(ct), job2.CleanupAsync(ct));

        Assert.Equal(30, results[0].TotalDeleted + results[1].TotalDeleted);
        Assert.Empty(await GetRemainingEventIdsAsync(schema, ct));
    }

    private async Task CreateOutboxSchemaAsync(string schema, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(cancellationToken);
        string sql = $"""
            CREATE SCHEMA "{schema}";
            CREATE TABLE "{schema}".outbox_messages (
                event_id uuid PRIMARY KEY,
                type varchar(256) NOT NULL,
                version integer NOT NULL,
                occurred_at timestamptz NOT NULL,
                correlation_id varchar(128) NULL,
                causation_id varchar(128) NULL,
                trace_parent varchar(128) NULL,
                aggregate_id varchar(128) NOT NULL,
                aggregate_version bigint NOT NULL,
                payload jsonb NOT NULL,
                processed_at timestamptz NULL,
                error text NULL,
                attempt_count integer NOT NULL DEFAULT 0,
                next_attempt_at timestamptz NULL,
                quarantined_at timestamptz NULL
            );
            """;
        await conn.ExecuteAsync(new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    private async Task<Guid> InsertRowAsync(
        string schema,
        DateTimeOffset occurredAt,
        DateTimeOffset? processedAt,
        CancellationToken cancellationToken,
        DateTimeOffset? quarantinedAt = null)
    {
        Guid eventId = Guid.CreateVersion7();
        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(cancellationToken);
        string sql = $"""
            INSERT INTO "{schema}".outbox_messages
                (event_id, type, version, occurred_at, correlation_id, causation_id, trace_parent, aggregate_id, aggregate_version, payload, processed_at, attempt_count, quarantined_at)
            VALUES
                (@EventId, 'orbit.test.event', 1, @OccurredAt, NULL, NULL, NULL, 'agg-1', 1, CAST(@Payload AS jsonb), @ProcessedAt, @AttemptCount, @QuarantinedAt);
            """;

        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                EventId = eventId,
                OccurredAt = occurredAt,
                Payload = "{}",
                ProcessedAt = processedAt,
                AttemptCount = quarantinedAt.HasValue ? 5 : 0,
                QuarantinedAt = quarantinedAt
            },
            cancellationToken: cancellationToken));

        return eventId;
    }

    private async Task<HashSet<Guid>> GetRemainingEventIdsAsync(string schema, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(cancellationToken);
        IEnumerable<Guid> ids = await conn.QueryAsync<Guid>(
            new CommandDefinition($"""SELECT event_id FROM "{schema}".outbox_messages;""", cancellationToken: cancellationToken));
        return [.. ids];
    }
}
