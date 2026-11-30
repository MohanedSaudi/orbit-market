using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

using RabbitMQ.Client;

using StackExchange.Redis;

namespace Orbit.BuildingBlocks.Infrastructure.Observability;

/// <summary>Readiness health check verifying PostgreSQL connectivity (<c>SELECT 1</c>).</summary>
public sealed class PostgresHealthCheck : IHealthCheck, IDisposable
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);

    private readonly IDbConnectionFactory? _connectionFactory;
    private readonly NpgsqlDataSource? _ownedDataSource;

    public PostgresHealthCheck(IDbConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
    }

    public PostgresHealthCheck(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _ownedDataSource = NpgsqlDataSource.Create(connectionString);
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(ProbeTimeout);

        try
        {
            if (_connectionFactory is not null)
            {
                await using System.Data.Common.DbConnection connection = await _connectionFactory
                    .OpenReadConnectionAsync(timeoutCts.Token)
                    .ConfigureAwait(false);
                await using System.Data.Common.DbCommand cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT 1;";
                _ = await cmd.ExecuteScalarAsync(timeoutCts.Token).ConfigureAwait(false);
                return HealthCheckResult.Healthy();
            }

            await using NpgsqlConnection npgsqlConnection = await _ownedDataSource!
                .OpenConnectionAsync(timeoutCts.Token)
                .ConfigureAwait(false);
            await using var npgsqlCmd = new NpgsqlCommand("SELECT 1;", npgsqlConnection);
            _ = await npgsqlCmd.ExecuteScalarAsync(timeoutCts.Token).ConfigureAwait(false);
            return HealthCheckResult.Healthy();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Never expose connection string or internal exception details in readiness responses.
            return HealthCheckResult.Unhealthy("PostgreSQL readiness check failed.");
        }
    }

    public void Dispose() => _ownedDataSource?.Dispose();
}

/// <summary>Readiness health check verifying RabbitMQ broker connectivity.</summary>
public sealed class RabbitMqHealthCheck : IHealthCheck, IAsyncDisposable
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);

    private readonly IRabbitMqConnectionProvider? _connectionProvider;
    private readonly string? _connectionString;
    private readonly SemaphoreSlim _sync = new(1, 1);
    private IConnection? _ownedConnection;

    public RabbitMqHealthCheck(IRabbitMqConnectionProvider connectionProvider)
    {
        ArgumentNullException.ThrowIfNull(connectionProvider);
        _connectionProvider = connectionProvider;
    }

    public RabbitMqHealthCheck(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(ProbeTimeout);

        try
        {
            if (_connectionProvider is not null)
            {
                IConnection connection = await _connectionProvider
                    .GetConnectionAsync(timeoutCts.Token)
                    .ConfigureAwait(false);
                return connection.IsOpen
                    ? HealthCheckResult.Healthy()
                    : HealthCheckResult.Unhealthy("RabbitMQ connection is closed.");
            }

            if (_ownedConnection is { IsOpen: true })
            {
                return HealthCheckResult.Healthy();
            }

            await _sync.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
            try
            {
                if (_ownedConnection is { IsOpen: true })
                {
                    return HealthCheckResult.Healthy();
                }

                if (_ownedConnection is not null)
                {
                    await _ownedConnection.DisposeAsync().ConfigureAwait(false);
                    _ownedConnection = null;
                }

                var factory = new ConnectionFactory
                {
                    Uri = new Uri(_connectionString!),
                    RequestedConnectionTimeout = ProbeTimeout,
                    AutomaticRecoveryEnabled = true,
                };
                _ownedConnection = await factory.CreateConnectionAsync(timeoutCts.Token).ConfigureAwait(false);
                return _ownedConnection.IsOpen
                    ? HealthCheckResult.Healthy()
                    : HealthCheckResult.Unhealthy("RabbitMQ connection is closed.");
            }
            finally
            {
                _sync.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return HealthCheckResult.Unhealthy("RabbitMQ readiness check failed.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_ownedConnection is not null)
        {
            await _ownedConnection.DisposeAsync().ConfigureAwait(false);
            _ownedConnection = null;
        }

        _sync.Dispose();
    }
}

/// <summary>Readiness health check verifying Redis connectivity (<c>PING</c>).</summary>
public sealed class RedisHealthCheck : IHealthCheck, IAsyncDisposable
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);

    private readonly IConnectionMultiplexer? _multiplexer;
    private readonly string? _connectionString;
    private readonly SemaphoreSlim _sync = new(1, 1);
    private ConnectionMultiplexer? _ownedMultiplexer;

    public RedisHealthCheck(IConnectionMultiplexer multiplexer)
    {
        ArgumentNullException.ThrowIfNull(multiplexer);
        _multiplexer = multiplexer;
    }

    public RedisHealthCheck(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(ProbeTimeout);

        try
        {
            IConnectionMultiplexer mux = _multiplexer ?? await GetOrConnectAsync(timeoutCts.Token).ConfigureAwait(false);
            if (!mux.IsConnected)
            {
                return HealthCheckResult.Unhealthy("Redis connection is not established.");
            }

            _ = await mux.GetDatabase().PingAsync().WaitAsync(timeoutCts.Token).ConfigureAwait(false);
            return HealthCheckResult.Healthy();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return HealthCheckResult.Unhealthy("Redis readiness check failed.");
        }
    }

    private async Task<ConnectionMultiplexer> GetOrConnectAsync(CancellationToken cancellationToken)
    {
        if (_ownedMultiplexer is { IsConnected: true })
        {
            return _ownedMultiplexer;
        }

        await _sync.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_ownedMultiplexer is { IsConnected: true })
            {
                return _ownedMultiplexer;
            }

            ConfigurationOptions options = ConfigurationOptions.Parse(_connectionString!);
            options.AbortOnConnectFail = false;
            options.ConnectTimeout = (int)ProbeTimeout.TotalMilliseconds;
            _ownedMultiplexer = await ConnectionMultiplexer.ConnectAsync(options).WaitAsync(cancellationToken).ConfigureAwait(false);
            return _ownedMultiplexer;
        }
        finally
        {
            _sync.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_ownedMultiplexer is not null)
        {
            await _ownedMultiplexer.DisposeAsync().ConfigureAwait(false);
            _ownedMultiplexer = null;
        }

        _sync.Dispose();
    }
}

/// <summary>HealthCheck builder extensions for Orbit's PostgreSQL, RabbitMQ, and Redis readiness checks.</summary>
public static class DependencyHealthChecksExtensions
{
    public static IHealthChecksBuilder AddOrbitPostgresHealthCheck(
        this IHealthChecksBuilder builder,
        string? connectionString = null,
        string name = "postgres")
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Add(new HealthCheckRegistration(
            name,
            sp =>
            {
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    return new PostgresHealthCheck(connectionString);
                }

                IDbConnectionFactory? factory = sp.GetService<IDbConnectionFactory>();
                return factory is not null
                    ? new PostgresHealthCheck(factory)
                    : throw new InvalidOperationException($"No IDbConnectionFactory or connection string configured for health check '{name}'.");
            },
            failureStatus: HealthStatus.Unhealthy,
            tags: ["ready"]));
    }

    public static IHealthChecksBuilder AddOrbitRabbitMqHealthCheck(
        this IHealthChecksBuilder builder,
        string? connectionString = null,
        string name = "rabbitmq")
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Add(new HealthCheckRegistration(
            name,
            sp =>
            {
                IRabbitMqConnectionProvider? provider = sp.GetService<IRabbitMqConnectionProvider>();
                if (provider is not null)
                {
                    return new RabbitMqHealthCheck(provider);
                }

                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    return new RabbitMqHealthCheck(connectionString);
                }

                throw new InvalidOperationException($"No IRabbitMqConnectionProvider or connection string configured for health check '{name}'.");
            },
            failureStatus: HealthStatus.Unhealthy,
            tags: ["ready"]));
    }

    public static IHealthChecksBuilder AddOrbitRedisHealthCheck(
        this IHealthChecksBuilder builder,
        string? connectionString = null,
        string name = "redis")
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Add(new HealthCheckRegistration(
            name,
            sp =>
            {
                IConnectionMultiplexer? mux = sp.GetService<IConnectionMultiplexer>();
                if (mux is not null)
                {
                    return new RedisHealthCheck(mux);
                }

                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    return new RedisHealthCheck(connectionString);
                }

                throw new InvalidOperationException($"No IConnectionMultiplexer or connection string configured for health check '{name}'.");
            },
            failureStatus: HealthStatus.Unhealthy,
            tags: ["ready"]));
    }
}
