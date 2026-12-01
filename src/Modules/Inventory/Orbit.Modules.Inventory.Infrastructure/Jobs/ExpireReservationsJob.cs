using System.Data;
using System.Data.Common;
using System.Diagnostics;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Application.Reservations.ExpireReservations;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Infrastructure.Persistence;

namespace Orbit.Modules.Inventory.Infrastructure.Jobs;

public sealed class ExpireReservationsOptions
{
    public const string DefaultCronExpression = "* * * * *";

    public int BatchSize { get; init; } = 100;

    public int MaxBatchesPerRun { get; init; } = 50;

    public string CronExpression { get; init; } = DefaultCronExpression;

    public void Validate()
    {
        if (BatchSize is < 1 or > ExpireReservationsCommandValidator.MaxBatchSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BatchSize),
                $"BatchSize must be between 1 and {ExpireReservationsCommandValidator.MaxBatchSize}.");
        }

        if (MaxBatchesPerRun is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxBatchesPerRun), "MaxBatchesPerRun must be between 1 and 1000.");
        }

        if (string.IsNullOrWhiteSpace(CronExpression))
        {
            throw new ArgumentException("CronExpression must be provided.", nameof(CronExpression));
        }
    }
}

public sealed record ExpireReservationsJobResult(
    int TotalExpired,
    int TotalUnitsReleased,
    int BatchesExecuted);

internal interface IExpiredReservationSqlSession
{
    bool HasActiveTransaction { get; }

    Task<IReadOnlyList<Guid>> LockExpiredReservationIdsAsync(
        string sql,
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<Reservation>> LoadByIdsWithLinesAsync(
        IReadOnlyCollection<ReservationId> reservationIds,
        CancellationToken cancellationToken);
}

internal sealed class EfCoreExpiredReservationSqlSession(
    InventoryDbContext dbContext) : IExpiredReservationSqlSession
{
    public bool HasActiveTransaction => dbContext.Database.CurrentTransaction is not null;

    public async Task<IReadOnlyList<Guid>> LockExpiredReservationIdsAsync(
        string sql,
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        DbTransaction? transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();
        IEnumerable<Guid> rows = await connection.QueryAsync<Guid>(
            new CommandDefinition(
                commandText: sql,
                parameters: new { AsOfUtc = asOfUtc.ToUniversalTime(), BatchSize = batchSize },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        return [.. rows];
    }

    public async Task<IReadOnlyList<Reservation>> LoadByIdsWithLinesAsync(
        IReadOnlyCollection<ReservationId> reservationIds,
        CancellationToken cancellationToken)
    {
        if (reservationIds.Count == 0)
        {
            return [];
        }

        return await dbContext.Reservations
            .Include("_lines")
            .Where(r => reservationIds.Contains(r.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}

/// <summary>
/// Claims bounded batches of expired <see cref="Reservation"/> rows with PostgreSQL
/// <c>FOR UPDATE SKIP LOCKED</c> so concurrent Worker replicas never contend on the same rows.
/// </summary>
internal sealed class PostgresExpiredReservationBatchClaimer(
    IExpiredReservationSqlSession sqlSession) : IExpiredReservationBatchClaimer
{
    internal const string ClaimExpiredBatchSql = """
        SELECT id
        FROM inventory.reservations
        WHERE status = 'Active'
          AND expires_at <= @AsOfUtc
        ORDER BY expires_at ASC, id ASC
        LIMIT @BatchSize
        FOR UPDATE SKIP LOCKED;
        """;

    public async Task<IReadOnlyList<Reservation>> ClaimExpiredBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        if (!sqlSession.HasActiveTransaction)
        {
            throw new InvalidOperationException(
                "An active database transaction is required to hold FOR UPDATE SKIP LOCKED reservation locks.");
        }

        IReadOnlyList<Guid> lockedRawIds = await sqlSession
            .LockExpiredReservationIdsAsync(ClaimExpiredBatchSql, asOfUtc, batchSize, cancellationToken)
            .ConfigureAwait(false);

        if (lockedRawIds.Count == 0)
        {
            return [];
        }

        ReservationId[] lockedIds = [.. lockedRawIds.Select(ReservationId.From)];
        IReadOnlyList<Reservation> loaded = await sqlSession
            .LoadByIdsWithLinesAsync(lockedIds, cancellationToken)
            .ConfigureAwait(false);

        Dictionary<ReservationId, Reservation> byId = loaded.ToDictionary(static r => r.Id);
        List<Reservation> ordered = new(loaded.Count);
        foreach (ReservationId id in lockedIds)
        {
            if (byId.TryGetValue(id, out Reservation? reservation))
            {
                ordered.Add(reservation);
            }
        }

        return ordered;
    }
}

/// <summary>
/// Hangfire-schedulable recurring job that drains expired unpaid inventory reservations in bounded
/// transactional batches safe across concurrent Worker replicas.
/// </summary>
public sealed class ExpireReservationsJob
{
    public const string JobId = "inventory-expire-reservations";

    public const string DefaultCronExpression = ExpireReservationsOptions.DefaultCronExpression;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ExpireReservationsOptions _options;
    private readonly ILogger<ExpireReservationsJob> _logger;

    public ExpireReservationsJob(
        IServiceScopeFactory scopeFactory,
        ExpireReservationsOptions options,
        ILogger<ExpireReservationsJob> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    public async Task<ExpireReservationsJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        using Activity? activity = InventoryTelemetry.ActivitySource.StartActivity("inventory.jobs.expire_reservations");
        activity?.SetTag("orbit.job.name", JobId);
        activity?.SetTag("orbit.inventory.batch_size", _options.BatchSize);

        int totalExpired = 0;
        int totalUnitsReleased = 0;
        int batchesExecuted = 0;

        for (int batch = 0; batch < _options.MaxBatchesPerRun; batch++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            Result<ExpireReservationsResult> result = await dispatcher
                .SendAsync(new ExpireReservationsCommand(_options.BatchSize), cancellationToken)
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                activity?.SetStatus(ActivityStatusCode.Error, result.Error.Code);
                throw new InvalidOperationException(
                    $"ExpireReservations batch {batch + 1} failed with {result.Error.Code}: {result.Error.Description}");
            }

            batchesExecuted++;
            totalExpired += result.Value.ExpiredCount;
            totalUnitsReleased += result.Value.UnitsReleased;

            if (result.Value.ExpiredCount < _options.BatchSize)
            {
                break;
            }
        }

        activity?.SetTag("orbit.inventory.total_expired", totalExpired);
        activity?.SetTag("orbit.inventory.total_units_released", totalUnitsReleased);
        activity?.SetTag("orbit.inventory.batches_executed", batchesExecuted);
        InventoryTelemetry.ExpireReservationsJobCompleted(_logger, totalExpired, totalUnitsReleased, batchesExecuted);

        return new ExpireReservationsJobResult(totalExpired, totalUnitsReleased, batchesExecuted);
    }
}
