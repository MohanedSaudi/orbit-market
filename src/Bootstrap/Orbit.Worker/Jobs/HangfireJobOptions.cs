using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

namespace Orbit.Worker.Jobs;

/// <summary>
/// Configuration for the isolated Hangfire PostgreSQL job host (<c>orbit_jobs</c>),
/// admin dashboard authorization, and recurring <see cref="OutboxCleanupJob"/>.
/// </summary>
public sealed class HangfireJobOptions
{
    public const string SectionName = "Hangfire";

    public const string DefaultDatabaseName = "orbit_jobs";

    public const string DefaultSchemaName = "hangfire";

    public const string DefaultDashboardPath = "/hangfire";

    public const string DefaultDashboardPolicy = "Admin";

    /// <summary>Connection string targeting the isolated Hangfire PostgreSQL database (<c>orbit_jobs</c>).</summary>
    public string ConnectionString { get; init; } = string.Empty;

    /// <summary>PostgreSQL schema inside <c>orbit_jobs</c> dedicated to Hangfire tables.</summary>
    public string SchemaName { get; init; } = DefaultSchemaName;

    /// <summary>Maximum Npgsql connection pool size for Hangfire storage and idempotency checks.</summary>
    public int MaxPoolSize { get; init; } = 10;

    /// <summary>Minimum Npgsql connection pool size for Hangfire storage.</summary>
    public int MinPoolSize { get; init; } = 1;

    /// <summary>Database command timeout applied to the Hangfire connection string.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Polling interval used by Hangfire PostgreSQL workers when queues are idle.</summary>
    public TimeSpan QueuePollInterval { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Number of concurrent Hangfire background worker threads.</summary>
    public int WorkerCount { get; init; } = Math.Max(2, Environment.ProcessorCount);

    /// <summary>Ordered Hangfire queue names processed by this worker host.</summary>
    public IReadOnlyList<string> Queues { get; init; } = ["critical", "default", "maintenance"];

    /// <summary>Request path where the Hangfire dashboard is mapped.</summary>
    public string DashboardPath { get; init; } = DefaultDashboardPath;

    /// <summary>ASP.NET Core authorization policy required to access the Hangfire dashboard.</summary>
    public string DashboardAuthorizationPolicy { get; init; } = DefaultDashboardPolicy;

    /// <summary>Whether Hangfire should provision its PostgreSQL schema automatically on startup.</summary>
    public bool PrepareSchemaIfNecessary { get; init; } = true;

    /// <summary>Lease duration after which an uncompleted in-flight idempotency claim may be reclaimed.</summary>
    public TimeSpan IdempotencyLeaseDuration { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>Configuration for the recurring processed-outbox cleanup job.</summary>
    public OutboxCleanupOptions OutboxCleanup { get; init; } = new();

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            throw new ArgumentException("Hangfire ConnectionString must be provided.", nameof(ConnectionString));
        }

        MessagingIdentifiers.ValidateSchemaName(SchemaName);

        if (MaxPoolSize is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxPoolSize), "MaxPoolSize must be between 1 and 100.");
        }

        if (MinPoolSize < 0 || MinPoolSize > MaxPoolSize)
        {
            throw new ArgumentOutOfRangeException(nameof(MinPoolSize), "MinPoolSize must be between 0 and MaxPoolSize.");
        }

        if (CommandTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(CommandTimeout), "CommandTimeout must be greater than zero.");
        }

        if (QueuePollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(QueuePollInterval), "QueuePollInterval must be greater than zero.");
        }

        if (WorkerCount is < 1 or > 64)
        {
            throw new ArgumentOutOfRangeException(nameof(WorkerCount), "WorkerCount must be between 1 and 64.");
        }

        if (Queues is null || Queues.Count == 0 || Queues.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("At least one non-empty Hangfire queue name must be configured.", nameof(Queues));
        }

        if (string.IsNullOrWhiteSpace(DashboardPath) || !DashboardPath.StartsWith('/'))
        {
            throw new ArgumentException("DashboardPath must start with '/'.", nameof(DashboardPath));
        }

        if (string.IsNullOrWhiteSpace(DashboardAuthorizationPolicy))
        {
            throw new ArgumentException("DashboardAuthorizationPolicy must be provided.", nameof(DashboardAuthorizationPolicy));
        }

        if (IdempotencyLeaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(IdempotencyLeaseDuration), "IdempotencyLeaseDuration must be greater than zero.");
        }

        ArgumentNullException.ThrowIfNull(OutboxCleanup);
        OutboxCleanup.Validate();
    }

    /// <summary>Builds a connection string with explicit isolated pool bounds for Hangfire.</summary>
    public string BuildPoolConnectionString()
    {
        Validate();
        var builder = new NpgsqlConnectionStringBuilder(ConnectionString)
        {
            Pooling = true,
            MinPoolSize = MinPoolSize,
            MaxPoolSize = MaxPoolSize,
            CommandTimeout = Math.Max(1, (int)Math.Ceiling(CommandTimeout.TotalSeconds))
        };
        return builder.ConnectionString;
    }
}

/// <summary>Configuration for <see cref="OutboxCleanupJob"/>.</summary>
public sealed class OutboxCleanupOptions
{
    public const string DefaultJobId = "outbox-cleanup";

    public const string DefaultCronExpression = "0 * * * *";

    /// <summary>Whether the recurring processed-outbox cleanup job is enabled.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Recurring cron expression (UTC) for outbox cleanup.</summary>
    public string CronExpression { get; init; } = DefaultCronExpression;

    /// <summary>Age threshold beyond which processed outbox rows are eligible for deletion.</summary>
    public TimeSpan RetentionPeriod { get; init; } = TimeSpan.FromDays(7);

    /// <summary>Maximum number of rows locked and deleted per <c>SKIP LOCKED</c> chunk.</summary>
    public int ChunkSize { get; init; } = 1000;

    /// <summary>Maximum number of chunks deleted per schema in a single job execution.</summary>
    public int MaxChunksPerRun { get; init; } = 50;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(CronExpression))
        {
            throw new ArgumentException("CronExpression must be provided.", nameof(CronExpression));
        }

        if (RetentionPeriod <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(RetentionPeriod), "RetentionPeriod must be greater than zero.");
        }

        if (ChunkSize is < 1 or > 10_000)
        {
            throw new ArgumentOutOfRangeException(nameof(ChunkSize), "ChunkSize must be between 1 and 10000.");
        }

        if (MaxChunksPerRun is < 1 or > 1_000)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxChunksPerRun), "MaxChunksPerRun must be between 1 and 1000.");
        }
    }
}
