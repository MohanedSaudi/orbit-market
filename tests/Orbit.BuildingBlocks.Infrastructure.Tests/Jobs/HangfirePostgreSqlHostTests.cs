using System.Diagnostics;

using Dapper;

using Hangfire;
using Hangfire.PostgreSql;
using Hangfire.Storage;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Worker.Jobs;
using Orbit.Worker.Outbox;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Jobs;

[Collection(PostgresTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class HangfirePostgreSqlHostTests(PostgresFixture postgres)
{
    [Fact]
    public async Task AddOrbitHangfireWorker_BootsInIsolatedOrbitJobsDatabase_AndExecutesEnqueuedAndRecurringJobsWithTraceContext()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string jobsDbName = $"orbit_jobs_{suffix}";
        string outboxSchema = $"outbox_hf_{suffix}";

        await CreateDatabaseAsync(jobsDbName, ct);
        await CreateOutboxSchemaWithStaleRowAsync(outboxSchema, ct);

        var jobsConnBuilder = new NpgsqlConnectionStringBuilder(postgres.AdminConnectionString)
        {
            Database = jobsDbName
        };

        await using var outboxDataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var outboxConnectionFactory = new NpgsqlConnectionFactory(outboxDataSource);

        var hangfireOptions = new HangfireJobOptions
        {
            ConnectionString = jobsConnBuilder.ConnectionString,
            MaxPoolSize = 5,
            MinPoolSize = 1,
            WorkerCount = 2,
            QueuePollInterval = TimeSpan.FromMilliseconds(200),
            OutboxCleanup = new OutboxCleanupOptions
            {
                Enabled = true,
                CronExpression = "0 * * * *",
                RetentionPeriod = TimeSpan.FromDays(7),
                ChunkSize = 100,
                MaxChunksPerRun = 5
            }
        };

        var recorder = new ProbeJobRecorder();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(recorder);
        services.AddOutboxSchema($"mod_{suffix}", outboxSchema, _ => outboxConnectionFactory);
        services.AddOrbitHangfireWorker(hangfireOptions);
        services.AddSingleton<ProbeTraceJob>();
        services.AddSingleton<IOrbitJob>(sp => sp.GetRequiredService<ProbeTraceJob>());

        await using ServiceProvider provider = services.BuildServiceProvider();
        IHostedService[] hostedServices = [.. provider.GetServices<IHostedService>()];

        foreach (IHostedService hostedService in hostedServices)
        {
            await hostedService.StartAsync(ct);
        }

        try
        {
            List<Activity> capturedActivities = [];
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == JobTelemetry.ActivitySourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = activity => capturedActivities.Add(activity)
            };
            ActivitySource.AddActivityListener(listener);

            // Verify recurring OutboxCleanupJob was registered in Hangfire storage in the isolated DB.
            JobStorage storage = provider.GetRequiredService<JobStorage>();
            Assert.IsType<PostgreSqlStorage>(storage);

            using (IStorageConnection connection = storage.GetConnection())
            {
                List<RecurringJobDto> recurringJobs = connection.GetRecurringJobs();
                Assert.Contains(recurringJobs, j => j.Id == OutboxCleanupOptions.DefaultJobId);
            }

            // Enqueue a job while an active W3C parent Activity is open and confirm trace context propagates to the Hangfire worker.
            string expectedTraceId;
            using (var clientActivity = new Activity("http-enqueue-test"))
            {
                clientActivity.SetIdFormat(ActivityIdFormat.W3C);
                clientActivity.Start();
                expectedTraceId = clientActivity.TraceId.ToHexString();

                IBackgroundJobClient client = provider.GetRequiredService<IBackgroundJobClient>();
                client.Enqueue<OrbitJobRunner>(runner => runner.RunRegisteredJobAsync("probe-trace", null, CancellationToken.None));
                clientActivity.Stop();
            }

            // Also trigger OutboxCleanupJob immediately via Hangfire IRecurringJobManager.
            IRecurringJobManager recurringJobManager = provider.GetRequiredService<IRecurringJobManager>();
            recurringJobManager.Trigger(OutboxCleanupOptions.DefaultJobId);

            // Wait for both jobs to execute inside the Hangfire server.
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));

            string? observedTraceId = await recorder.Completed.Task.WaitAsync(timeoutCts.Token);
            Assert.Equal(expectedTraceId, observedTraceId);

            while (await CountOutboxRowsAsync(outboxSchema, timeoutCts.Token) > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), timeoutCts.Token);
            }

            // Verify Hangfire tables exist only in orbit_jobs_<suffix> and NOT in the OLTP test database.
            await using NpgsqlConnection oltpConn = await postgres.OpenAdminConnectionAsync(ct);
            bool hangfireSchemaInOltp = await oltpConn.ExecuteScalarAsync<bool>(
                new CommandDefinition(
                    "SELECT EXISTS (SELECT 1 FROM information_schema.schemata WHERE schema_name = 'hangfire');",
                    cancellationToken: ct));
            Assert.False(hangfireSchemaInOltp);

            Assert.Contains(capturedActivities, a => a.OperationName == "job.probe-trace" && a.TraceId.ToHexString() == expectedTraceId);
        }
        finally
        {
            for (int i = hostedServices.Length - 1; i >= 0; i--)
            {
                await hostedServices[i].StopAsync(CancellationToken.None);
            }
        }
    }

    [Fact]
    public void HangfireJobOptions_Validate_RejectsInvalidPoolOrChunkConfiguration()
    {
        var missingConn = new HangfireJobOptions { ConnectionString = "   " };
        Assert.Throws<ArgumentException>(() => missingConn.Validate());

        var badPool = new HangfireJobOptions
        {
            ConnectionString = "Host=localhost;Database=orbit_jobs",
            MinPoolSize = 20,
            MaxPoolSize = 5
        };
        Assert.Throws<ArgumentOutOfRangeException>(() => badPool.Validate());

        var badChunk = new HangfireJobOptions
        {
            ConnectionString = "Host=localhost;Database=orbit_jobs",
            OutboxCleanup = new OutboxCleanupOptions { ChunkSize = 0 }
        };
        Assert.Throws<ArgumentOutOfRangeException>(() => badChunk.Validate());
    }

    private async Task CreateDatabaseAsync(string databaseName, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(new CommandDefinition($"""CREATE DATABASE "{databaseName}";""", cancellationToken: cancellationToken));
    }

    private async Task CreateOutboxSchemaWithStaleRowAsync(string schema, CancellationToken cancellationToken)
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
            INSERT INTO "{schema}".outbox_messages
                (event_id, type, version, occurred_at, aggregate_id, aggregate_version, payload, processed_at)
            VALUES
                (@EventId, 'orbit.stale.test', 1, @OccurredAt, 'agg-stale', 1, CAST(@Payload AS jsonb), @ProcessedAt);
            """;

        DateTimeOffset staleTime = TimeProvider.System.GetUtcNow().AddDays(-10);
        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new { EventId = Guid.CreateVersion7(), OccurredAt = staleTime.AddMinutes(-5), Payload = "{}", ProcessedAt = staleTime },
            cancellationToken: cancellationToken));
    }

    private async Task<int> CountOutboxRowsAsync(string schema, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(cancellationToken);
        return await conn.ExecuteScalarAsync<int>(
            new CommandDefinition($"""SELECT COUNT(*) FROM "{schema}".outbox_messages;""", cancellationToken: cancellationToken));
    }

    private sealed class ProbeJobRecorder
    {
        public TaskCompletionSource<string?> Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class ProbeTraceJob(ProbeJobRecorder recorder) : IOrbitJob
    {
        public string JobName => "probe-trace";

        public Task ExecuteAsync(OrbitJobContext context, CancellationToken cancellationToken)
        {
            recorder.Completed.TrySetResult(Activity.Current?.TraceId.ToHexString());
            return Task.CompletedTask;
        }
    }
}
