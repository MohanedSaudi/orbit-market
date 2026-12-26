using System.Data.Common;

using Dapper;

using Microsoft.AspNetCore.Builder;

using Orbit.BuildingBlocks.Infrastructure.Observability;
using Orbit.ServiceDefaults;
using Orbit.Worker.Outbox;

namespace Orbit.Worker.Observability;

/// <summary>Host assembly marker for integration and smoke test factories.</summary>
public sealed class WorkerHostMarker;

/// <summary>Observability, outbox lag gauge monitoring, and readiness health checks for <c>Orbit.Worker</c>.</summary>
public static class WorkerObservabilityExtensions
{
    public static WebApplicationBuilder AddWorkerObservability(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddServiceDefaults(options =>
        {
            options.ServiceName = "Orbit.Worker";
            options.EnableAspNetCoreInstrumentation = true;
            options.EnableHttpClientInstrumentation = true;
            options.EnableNpgsqlInstrumentation = true;
        });

        IHealthChecksBuilder healthChecks = builder.Services.AddHealthChecks();

        string? orbitConn = builder.Configuration.GetConnectionString("orbit");
        if (!string.IsNullOrWhiteSpace(orbitConn))
        {
            healthChecks.AddOrbitPostgresHealthCheck(orbitConn, name: "postgres-orbit");
        }

        string? jobsConn = builder.Configuration.GetConnectionString("orbit-jobs");
        if (!string.IsNullOrWhiteSpace(jobsConn))
        {
            healthChecks.AddOrbitPostgresHealthCheck(jobsConn, name: "postgres-jobs");
        }

        string? rabbitConn = builder.Configuration.GetConnectionString("rabbitmq");
        if (!string.IsNullOrWhiteSpace(rabbitConn))
        {
            healthChecks.AddOrbitRabbitMqHealthCheck(rabbitConn, name: "rabbitmq");
        }

        string? redisConn = builder.Configuration.GetConnectionString("redis");
        if (!string.IsNullOrWhiteSpace(redisConn))
        {
            healthChecks.AddOrbitRedisHealthCheck(redisConn, name: "redis");
        }

        builder.Services.AddHostedService<OutboxLagMonitor>();

        return builder;
    }

    public static WebApplication UseWorkerObservability(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseOrbitObservability();
        return app;
    }
}

/// <summary>Periodically samples pending outbox count and oldest unprocessed age into OTel observable gauges.</summary>
internal sealed class OutboxLagMonitor(
    IEnumerable<OutboxSchemaRegistration> registrations,
    TimeProvider timeProvider,
    ILogger<OutboxLagMonitor> logger) : BackgroundService
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(15);
    private readonly IReadOnlyList<OutboxSchemaRegistration> _registrations = [.. registrations];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_registrations.Count == 0)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await SampleAllAsync(stoppingToken).ConfigureAwait(false);
            await Task.Delay(SampleInterval, timeProvider, stoppingToken).ConfigureAwait(false);
        }
    }

    internal async Task SampleAllAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        foreach (OutboxSchemaRegistration registration in _registrations)
        {
            try
            {
                await using DbConnection connection = await registration.ConnectionFactory
                    .OpenReadConnectionAsync(cancellationToken)
                    .ConfigureAwait(false);

                string sql = $"""
                    SELECT COUNT(*)::bigint AS PendingCount,
                           MIN(occurred_at) AS OldestOccurredAt
                    FROM "{registration.Schema}".outbox_messages
                    WHERE processed_at IS NULL
                      AND quarantined_at IS NULL;
                    """;

                OutboxLagRow row = await connection.QuerySingleAsync<OutboxLagRow>(
                    new CommandDefinition(sql, cancellationToken: cancellationToken)).ConfigureAwait(false);

                double lagSeconds = row.OldestOccurredAt.HasValue
                    ? Math.Max(0d, (now - row.OldestOccurredAt.Value).TotalSeconds)
                    : 0d;

                OrbitObservabilityTelemetry.RecordOutboxLag(
                    registration.Module,
                    registration.Schema,
                    row.PendingCount,
                    lagSeconds);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                OutboxLagLog.SampleFailed(logger, ex, registration.Schema);
            }
        }
    }

    private sealed class OutboxLagRow
    {
        public long PendingCount { get; init; }

        public DateTimeOffset? OldestOccurredAt { get; init; }
    }
}

internal static partial class OutboxLagLog
{
    [LoggerMessage(
        EventId = 9101,
        Level = LogLevel.Warning,
        Message = "Failed to sample outbox lag metrics for schema '{Schema}'.")]
    public static partial void SampleFailed(ILogger logger, Exception exception, string schema);
}
