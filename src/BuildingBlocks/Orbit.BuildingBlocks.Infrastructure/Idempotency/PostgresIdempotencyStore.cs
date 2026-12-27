using System.Data.Common;
using System.Diagnostics;

using Dapper;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.BuildingBlocks.Infrastructure.Idempotency;

internal static partial class PostgresIdempotencyLog
{
    [LoggerMessage(EventId = 2101, Level = LogLevel.Debug,
        Message = "Acquired idempotency reservation in schema '{Schema}' for scope '{Scope}'.")]
    public static partial void ReservationAcquired(ILogger logger, string schema, string scope);

    [LoggerMessage(EventId = 2102, Level = LogLevel.Warning,
        Message = "Idempotency payload hash mismatch in schema '{Schema}' for scope '{Scope}'.")]
    public static partial void PayloadHashMismatch(ILogger logger, string schema, string scope);

    [LoggerMessage(EventId = 2103, Level = LogLevel.Debug,
        Message = "Purged {PurgedCount} expired idempotency record(s) from schema '{Schema}'.")]
    public static partial void ExpiredRecordsPurged(ILogger logger, int purgedCount, string schema);
}

/// <summary>
/// Atomic PostgreSQL <see cref="IIdempotencyStore"/> using <c>INSERT ... ON CONFLICT (scope, idempotency_key)
/// DO UPDATE ... WHERE expires_at &lt;= @Now RETURNING id</c> over an independent pooled write connection so
/// <c>InProgress</c> reservations are immediately visible to concurrent callers without blocking on domain transactions.
/// </summary>
public sealed class PostgresIdempotencyStore : IIdempotencyStore
{
    private const int MaxAcquireAttempts = 3;

    private readonly IDbConnectionFactory _connectionFactory;
    private readonly string _schema;
    private readonly TimeProvider _timeProvider;
    private readonly IdempotencyOptions _options;
    private readonly ILogger<PostgresIdempotencyStore>? _logger;

    private readonly string _tryAcquireSql;
    private readonly string _selectExistingSql;
    private readonly string _completeSql;
    private readonly string _releaseSql;
    private readonly string _purgeExpiredSql;

    public PostgresIdempotencyStore(
        IDbConnectionFactory connectionFactory,
        string schema,
        TimeProvider timeProvider,
        IdempotencyOptions? options = null,
        ILogger<PostgresIdempotencyStore>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _connectionFactory = connectionFactory;
        _schema = IdempotencyRecordConfiguration.ValidateSchemaName(schema);
        _timeProvider = timeProvider;
        _options = options ?? new IdempotencyOptions();
        _logger = logger;

        if (_options.TimeToLive <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Idempotency TimeToLive must be positive.");
        }

        if (_options.InProgressTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Idempotency InProgressTimeout must be positive.");
        }

        if (_options.RetryAfterSeconds < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Idempotency RetryAfterSeconds must be at least 1.");
        }

        string qualifiedTable = $"\"{_schema}\".\"{IdempotencyRecordConfiguration.TableName}\"";

        _tryAcquireSql = $"""
            INSERT INTO {qualifiedTable} (
                id,
                scope,
                idempotency_key,
                request_hash,
                status,
                is_success,
                response_payload,
                error_code,
                error_description,
                error_type,
                error_validation_errors,
                created_at,
                completed_at,
                expires_at)
            VALUES (
                @Id,
                @Scope,
                @Key,
                @RequestHash,
                '{IdempotencyRecordStatuses.InProgress}',
                NULL,
                NULL,
                NULL,
                NULL,
                NULL,
                NULL,
                @Now,
                NULL,
                @ExpiresAt)
            ON CONFLICT (scope, idempotency_key) DO UPDATE
            SET id = EXCLUDED.id,
                request_hash = EXCLUDED.request_hash,
                status = '{IdempotencyRecordStatuses.InProgress}',
                is_success = NULL,
                response_payload = NULL,
                error_code = NULL,
                error_description = NULL,
                error_type = NULL,
                error_validation_errors = NULL,
                created_at = EXCLUDED.created_at,
                completed_at = NULL,
                expires_at = EXCLUDED.expires_at
            WHERE {qualifiedTable}.expires_at <= @Now
            RETURNING id;
            """;

        _selectExistingSql = $"""
            SELECT request_hash AS RequestHash,
                   status AS Status,
                   is_success AS IsSuccess,
                   response_payload::text AS ResponsePayload,
                   error_code AS ErrorCode,
                   error_description AS ErrorDescription,
                   error_type AS ErrorType,
                   error_validation_errors::text AS ErrorValidationErrors,
                   expires_at AS ExpiresAt
            FROM {qualifiedTable}
            WHERE scope = @Scope
              AND idempotency_key = @Key;
            """;

        _completeSql = $"""
            UPDATE {qualifiedTable}
            SET status = '{IdempotencyRecordStatuses.Completed}',
                is_success = @IsSuccess,
                response_payload = CAST(@ResponsePayload AS jsonb),
                error_code = @ErrorCode,
                error_description = @ErrorDescription,
                error_type = @ErrorType,
                error_validation_errors = CAST(@ErrorValidationErrors AS jsonb),
                completed_at = @CompletedAt,
                expires_at = @ExpiresAt
            WHERE id = @ReservationId
              AND scope = @Scope
              AND idempotency_key = @Key
              AND status = '{IdempotencyRecordStatuses.InProgress}';
            """;

        _releaseSql = $"""
            DELETE FROM {qualifiedTable}
            WHERE id = @ReservationId
              AND scope = @Scope
              AND idempotency_key = @Key
              AND status = '{IdempotencyRecordStatuses.InProgress}';
            """;

        _purgeExpiredSql = $"""
            DELETE FROM {qualifiedTable}
            WHERE id IN (
                SELECT id
                FROM {qualifiedTable}
                WHERE expires_at <= @Now
                ORDER BY expires_at
                LIMIT @BatchSize);
            """;
    }

    public async Task<IdempotencyEntry<TResponse>> TryBeginAsync<TResponse>(
        IdempotencyRequest request,
        CancellationToken cancellationToken)
        where TResponse : Result
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PersistenceTelemetry.ActivitySource.StartActivity("idempotency.try_begin");
        activity?.SetTag("orbit.db.schema", _schema);

        await using DbConnection connection = await _connectionFactory
            .OpenWriteConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        for (int attempt = 0; attempt < MaxAcquireAttempts; attempt++)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            DateTimeOffset expiresAt = now.Add(_options.InProgressTimeout);
            Guid reservationId = StronglyTypedId.NewGuid(_timeProvider);

            Guid? acquiredId = await connection.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                commandText: _tryAcquireSql,
                parameters: new
                {
                    Id = reservationId,
                    request.Scope,
                    request.Key,
                    request.RequestHash,
                    Now = now,
                    ExpiresAt = expiresAt
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

            if (acquiredId.HasValue)
            {
                activity?.SetTag("orbit.idempotency.outcome", "started");
                if (_logger is not null)
                {
                    PostgresIdempotencyLog.ReservationAcquired(_logger, _schema, request.Scope);
                }

                return IdempotencyEntry.Started<TResponse>(acquiredId.Value);
            }

            PersistedIdempotencyRow? existing = await connection.QuerySingleOrDefaultAsync<PersistedIdempotencyRow>(new CommandDefinition(
                commandText: _selectExistingSql,
                parameters: new { request.Scope, request.Key },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

            // Row was released or expired between the ON CONFLICT and SELECT -> retry acquire atomically.
            if (existing is null || existing.ExpiresAt <= now)
            {
                continue;
            }

            if (!string.Equals(existing.RequestHash, request.RequestHash, StringComparison.Ordinal))
            {
                activity?.SetTag("orbit.idempotency.outcome", "payload_mismatch");
                if (_logger is not null)
                {
                    PostgresIdempotencyLog.PayloadHashMismatch(_logger, _schema, request.Scope);
                }

                return IdempotencyEntry.PayloadMismatch<TResponse>();
            }

            if (string.Equals(existing.Status, IdempotencyRecordStatuses.InProgress, StringComparison.Ordinal))
            {
                activity?.SetTag("orbit.idempotency.outcome", "in_progress");
                return IdempotencyEntry.InProgress<TResponse>(_options.RetryAfterSeconds);
            }

            if (string.Equals(existing.Status, IdempotencyRecordStatuses.Completed, StringComparison.Ordinal))
            {
                var serialized = new SerializedIdempotencyResult(
                    IsSuccess: existing.IsSuccess ?? false,
                    ResponsePayload: existing.ResponsePayload,
                    ErrorCode: existing.ErrorCode,
                    ErrorDescription: existing.ErrorDescription,
                    ErrorType: existing.ErrorType,
                    ErrorValidationErrors: existing.ErrorValidationErrors);

                TResponse response = IdempotencyResultSerializer.Deserialize<TResponse>(serialized);
                activity?.SetTag("orbit.idempotency.outcome", "replayed");
                return IdempotencyEntry.Completed(response);
            }
        }

        activity?.SetTag("orbit.idempotency.outcome", "in_progress");
        return IdempotencyEntry.InProgress<TResponse>(_options.RetryAfterSeconds);
    }

    public async Task CompleteAsync<TResponse>(
        IdempotencyRequest request,
        Guid reservationId,
        TResponse response,
        CancellationToken cancellationToken)
        where TResponse : Result
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(response);

        using Activity? activity = PersistenceTelemetry.ActivitySource.StartActivity("idempotency.complete");
        activity?.SetTag("orbit.db.schema", _schema);

        SerializedIdempotencyResult serialized = IdempotencyResultSerializer.Serialize(response);
        DateTimeOffset completedAt = _timeProvider.GetUtcNow();
        DateTimeOffset expiresAt = completedAt.Add(_options.TimeToLive);

        await using DbConnection connection = await _connectionFactory
            .OpenWriteConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        await connection.ExecuteAsync(new CommandDefinition(
            commandText: _completeSql,
            parameters: new
            {
                ReservationId = reservationId,
                request.Scope,
                request.Key,
                serialized.IsSuccess,
                serialized.ResponsePayload,
                serialized.ErrorCode,
                serialized.ErrorDescription,
                serialized.ErrorType,
                serialized.ErrorValidationErrors,
                CompletedAt = completedAt,
                ExpiresAt = expiresAt
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task ReleaseAsync(
        IdempotencyRequest request,
        Guid reservationId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PersistenceTelemetry.ActivitySource.StartActivity("idempotency.release");
        activity?.SetTag("orbit.db.schema", _schema);

        await using DbConnection connection = await _connectionFactory
            .OpenWriteConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        await connection.ExecuteAsync(new CommandDefinition(
            commandText: _releaseSql,
            parameters: new
            {
                ReservationId = reservationId,
                request.Scope,
                request.Key
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>Deletes up to <paramref name="batchSize"/> expired idempotency rows using the <c>expires_at</c> index.</summary>
    public async Task<int> PurgeExpiredAsync(int batchSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await using DbConnection connection = await _connectionFactory
            .OpenWriteConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        int deleted = await connection.ExecuteAsync(new CommandDefinition(
            commandText: _purgeExpiredSql,
            parameters: new { Now = now, BatchSize = batchSize },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (deleted > 0 && _logger is not null)
        {
            PostgresIdempotencyLog.ExpiredRecordsPurged(_logger, deleted, _schema);
        }

        return deleted;
    }

    private sealed class PersistedIdempotencyRow
    {
        public string RequestHash { get; init; } = string.Empty;

        public string Status { get; init; } = string.Empty;

        public bool? IsSuccess { get; init; }

        public string? ResponsePayload { get; init; }

        public string? ErrorCode { get; init; }

        public string? ErrorDescription { get; init; }

        public int? ErrorType { get; init; }

        public string? ErrorValidationErrors { get; init; }

        public DateTimeOffset ExpiresAt { get; init; }
    }
}

/// <summary>Module-typed wrapper allowing multiple modules to each register their own schema-isolated PostgreSQL idempotency store.</summary>
public sealed class ModulePostgresIdempotencyStore<TRequestAssemblyMarker>(
    PostgresIdempotencyStore inner) : IIdempotencyStore
{
    public Task<IdempotencyEntry<TResponse>> TryBeginAsync<TResponse>(IdempotencyRequest request, CancellationToken cancellationToken)
        where TResponse : Result =>
        inner.TryBeginAsync<TResponse>(request, cancellationToken);

    public Task CompleteAsync<TResponse>(IdempotencyRequest request, Guid reservationId, TResponse response, CancellationToken cancellationToken)
        where TResponse : Result =>
        inner.CompleteAsync(request, reservationId, response, cancellationToken);

    public Task ReleaseAsync(IdempotencyRequest request, Guid reservationId, CancellationToken cancellationToken) =>
        inner.ReleaseAsync(request, reservationId, cancellationToken);
}

public static class IdempotencyInfrastructureServiceCollectionExtensions
{
    /// <summary>Registers a default <see cref="PostgresIdempotencyStore"/> targeting <paramref name="schema"/>.</summary>
    public static IServiceCollection AddPostgresIdempotencyStore(
        this IServiceCollection services,
        string schema,
        Action<IdempotencyOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        string validatedSchema = IdempotencyRecordConfiguration.ValidateSchemaName(schema);

        var options = new IdempotencyOptions();
        configure?.Invoke(options);

        services.AddOrbitIdempotency();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IIdempotencyStore>(sp => new PostgresIdempotencyStore(
            sp.GetRequiredService<IDbConnectionFactory>(),
            validatedSchema,
            sp.GetRequiredService<TimeProvider>(),
            options,
            sp.GetService<ILogger<PostgresIdempotencyStore>>()));

        return services;
    }

    /// <summary>
    /// Registers a module-isolated <see cref="PostgresIdempotencyStore"/> bound to commands in
    /// <typeparamref name="TRequestAssemblyMarker"/>'s assembly, using that module's schema and <see cref="IDbConnectionFactory"/>.
    /// </summary>
    public static IServiceCollection AddModulePostgresIdempotencyStore<TRequestAssemblyMarker>(
        this IServiceCollection services,
        string schema,
        Func<IServiceProvider, IDbConnectionFactory> connectionFactoryResolver,
        Action<IdempotencyOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(connectionFactoryResolver);
        string validatedSchema = IdempotencyRecordConfiguration.ValidateSchemaName(schema);

        var options = new IdempotencyOptions();
        configure?.Invoke(options);

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped(sp => new ModulePostgresIdempotencyStore<TRequestAssemblyMarker>(
            new PostgresIdempotencyStore(
                connectionFactoryResolver(sp),
                validatedSchema,
                sp.GetRequiredService<TimeProvider>(),
                options,
                sp.GetService<ILogger<PostgresIdempotencyStore>>())));

        services.AddModuleIdempotencyStore<TRequestAssemblyMarker, ModulePostgresIdempotencyStore<TRequestAssemblyMarker>>();
        return services;
    }
}
