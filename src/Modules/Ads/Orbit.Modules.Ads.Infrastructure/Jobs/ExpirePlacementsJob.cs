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
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.Placements.ExpirePlacements;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Infrastructure.Jobs;

public sealed class ExpirePlacementsOptions
{
    public const string DefaultCronExpression = "*/5 * * * *";

    public int BatchSize { get; init; } = 100;

    public int MaxBatchesPerRun { get; init; } = 50;

    public string CronExpression { get; init; } = DefaultCronExpression;

    public void Validate()
    {
        if (BatchSize is < 1 or > ExpirePlacementsCommandValidator.MaxBatchSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BatchSize),
                $"BatchSize must be between 1 and {ExpirePlacementsCommandValidator.MaxBatchSize}.");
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

public sealed record ExpirePlacementsJobResult(int TotalExpired, int BatchesExecuted);

internal sealed class PostgresExpiredPlacementBatchClaimer(AdsDbContext dbContext) : IExpiredPlacementBatchClaimer
{
    internal const string ClaimExpiredBatchSql = """
        SELECT id
        FROM ads.placement_bookings
        WHERE status IN ('Booked', 'Active')
          AND ends_at <= @AsOfUtc
        ORDER BY ends_at ASC, id ASC
        LIMIT @BatchSize
        FOR UPDATE SKIP LOCKED;
        """;

    public async Task<IReadOnlyList<PlacementBooking>> ClaimExpiredBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "An active database transaction is required to hold FOR UPDATE SKIP LOCKED placement locks.");
        }

        DbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        DbTransaction? transaction = dbContext.Database.CurrentTransaction.GetDbTransaction();
        IEnumerable<Guid> rows = await connection.QueryAsync<Guid>(
            new CommandDefinition(
                commandText: ClaimExpiredBatchSql,
                parameters: new { AsOfUtc = asOfUtc.ToUniversalTime(), BatchSize = batchSize },
                transaction: transaction,
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        PlacementBookingId[] lockedIds = [.. rows.Select(PlacementBookingId.From)];
        if (lockedIds.Length == 0)
        {
            return [];
        }

        List<PlacementBooking> loaded = await dbContext.PlacementBookings
            .Where(b => lockedIds.Contains(b.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<PlacementBookingId, PlacementBooking> byId = loaded.ToDictionary(static b => b.Id);
        List<PlacementBooking> ordered = new(loaded.Count);
        foreach (PlacementBookingId id in lockedIds)
        {
            if (byId.TryGetValue(id, out PlacementBooking? booking))
            {
                ordered.Add(booking);
            }
        }

        return ordered;
    }
}

/// <summary>
/// Hangfire-schedulable recurring job that expires ended placement bookings in bounded transactional batches.
/// </summary>
public sealed class ExpirePlacementsJob
{
    public const string JobId = "ads-expire-placements";

    public const string DefaultCronExpression = ExpirePlacementsOptions.DefaultCronExpression;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ExpirePlacementsOptions _options;
    private readonly ILogger<ExpirePlacementsJob> _logger;

    public ExpirePlacementsJob(
        IServiceScopeFactory scopeFactory,
        ExpirePlacementsOptions options,
        ILogger<ExpirePlacementsJob> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    public async Task<ExpirePlacementsJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.jobs.expire_placements");
        activity?.SetTag("orbit.job.name", JobId);
        activity?.SetTag("orbit.ads.batch_size", _options.BatchSize);

        int totalExpired = 0;
        int batchesExecuted = 0;

        for (int batch = 0; batch < _options.MaxBatchesPerRun; batch++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            Result<ExpirePlacementsResult> result = await dispatcher
                .SendAsync(new ExpirePlacementsCommand(_options.BatchSize), cancellationToken)
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                activity?.SetStatus(ActivityStatusCode.Error, result.Error.Code);
                throw new InvalidOperationException(
                    $"ExpirePlacements batch {batch + 1} failed with {result.Error.Code}: {result.Error.Description}");
            }

            batchesExecuted++;
            totalExpired += result.Value.ExpiredCount;

            if (result.Value.ExpiredCount < _options.BatchSize)
            {
                break;
            }
        }

        activity?.SetTag("orbit.ads.total_expired", totalExpired);
        activity?.SetTag("orbit.ads.batches_executed", batchesExecuted);
        AdsTelemetry.ExpirePlacementsJobCompleted(_logger, totalExpired, batchesExecuted);

        return new ExpirePlacementsJobResult(totalExpired, batchesExecuted);
    }
}
