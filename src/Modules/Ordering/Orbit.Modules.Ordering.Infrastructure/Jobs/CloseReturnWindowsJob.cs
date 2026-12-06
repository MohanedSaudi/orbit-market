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
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Application.Orders.CloseReturnWindows;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Infrastructure.Persistence;

namespace Orbit.Modules.Ordering.Infrastructure.Jobs;

public sealed class CloseReturnWindowsOptions
{
    public const string DefaultCronExpression = "*/15 * * * *";

    public int BatchSize { get; init; } = 100;

    public int MaxBatchesPerRun { get; init; } = 50;

    public string CronExpression { get; init; } = DefaultCronExpression;

    public void Validate()
    {
        if (BatchSize is < 1 or > CloseReturnWindowsCommandValidator.MaxBatchSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BatchSize),
                $"BatchSize must be between 1 and {CloseReturnWindowsCommandValidator.MaxBatchSize}.");
        }

        if (MaxBatchesPerRun is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxBatchesPerRun),
                "MaxBatchesPerRun must be between 1 and 1000.");
        }

        if (string.IsNullOrWhiteSpace(CronExpression))
        {
            throw new ArgumentException("CronExpression must be provided.", nameof(CronExpression));
        }
    }
}

public sealed record CloseReturnWindowsJobResult(
    int TotalClosed,
    int BatchesExecuted);

internal interface IReturnWindowSqlSession
{
    bool HasActiveTransaction { get; }

    Task<IReadOnlyList<Guid>> LockElapsedSubOrderIdsAsync(
        string sql,
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<SubOrder>> LoadByIdsAsync(
        IReadOnlyCollection<SubOrderId> subOrderIds,
        CancellationToken cancellationToken);
}

internal sealed class EfCoreReturnWindowSqlSession(
    OrderingDbContext dbContext) : IReturnWindowSqlSession
{
    public bool HasActiveTransaction => dbContext.Database.CurrentTransaction is not null;

    public async Task<IReadOnlyList<Guid>> LockElapsedSubOrderIdsAsync(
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

    public async Task<IReadOnlyList<SubOrder>> LoadByIdsAsync(
        IReadOnlyCollection<SubOrderId> subOrderIds,
        CancellationToken cancellationToken)
    {
        if (subOrderIds.Count == 0)
        {
            return [];
        }

        return await dbContext.SubOrders
            .Where(so => subOrderIds.Contains(so.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}

internal sealed class PostgresReturnWindowBatchClaimer(
    IReturnWindowSqlSession sqlSession) : IReturnWindowBatchClaimer
{
    internal const string ClaimElapsedBatchSql = """
        SELECT id
        FROM ordering.sub_orders
        WHERE status = 'Delivered'
          AND return_window_closes_at IS NOT NULL
          AND return_window_closes_at <= @AsOfUtc
        ORDER BY return_window_closes_at ASC, id ASC
        LIMIT @BatchSize
        FOR UPDATE SKIP LOCKED;
        """;

    public async Task<IReadOnlyList<SubOrder>> ClaimElapsedBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        if (!sqlSession.HasActiveTransaction)
        {
            throw new InvalidOperationException(
                "An active database transaction is required to hold FOR UPDATE SKIP LOCKED sub-order locks.");
        }

        IReadOnlyList<Guid> lockedRawIds = await sqlSession
            .LockElapsedSubOrderIdsAsync(ClaimElapsedBatchSql, asOfUtc, batchSize, cancellationToken)
            .ConfigureAwait(false);

        if (lockedRawIds.Count == 0)
        {
            return [];
        }

        SubOrderId[] lockedIds = [.. lockedRawIds.Select(SubOrderId.From)];
        IReadOnlyList<SubOrder> loaded = await sqlSession
            .LoadByIdsAsync(lockedIds, cancellationToken)
            .ConfigureAwait(false);

        Dictionary<SubOrderId, SubOrder> byId = loaded.ToDictionary(static so => so.Id);
        List<SubOrder> ordered = new(loaded.Count);
        foreach (SubOrderId id in lockedIds)
        {
            if (byId.TryGetValue(id, out SubOrder? subOrder))
            {
                ordered.Add(subOrder);
            }
        }

        return ordered;
    }
}

/// <summary>
/// Hangfire-schedulable recurring job that transitions <c>Delivered</c> sub-orders whose 14-day return window
/// has elapsed to <c>Completed</c> in bounded <c>FOR UPDATE SKIP LOCKED</c> batches, staging
/// <c>ReturnWindowClosed</c> and <c>OrderCompleted</c> via the transactional outbox. Per AR-04, never exposed over HTTP.
/// </summary>
public sealed class CloseReturnWindowsJob
{
    public const string JobId = "ordering-close-return-windows";

    public const string DefaultCronExpression = CloseReturnWindowsOptions.DefaultCronExpression;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly CloseReturnWindowsOptions _options;
    private readonly ILogger<CloseReturnWindowsJob> _logger;

    public CloseReturnWindowsJob(
        IServiceScopeFactory scopeFactory,
        CloseReturnWindowsOptions options,
        ILogger<CloseReturnWindowsJob> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    public async Task<CloseReturnWindowsJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.jobs.close_return_windows");
        activity?.SetTag("orbit.job.name", JobId);
        activity?.SetTag("orbit.ordering.batch_size", _options.BatchSize);

        int totalClosed = 0;
        int batchesExecuted = 0;

        for (int batch = 0; batch < _options.MaxBatchesPerRun; batch++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            Result<CloseReturnWindowsResult> result = await dispatcher
                .SendAsync(new CloseReturnWindowsCommand(_options.BatchSize), cancellationToken)
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                activity?.SetStatus(ActivityStatusCode.Error, result.Error.Code);
                throw new InvalidOperationException(
                    $"CloseReturnWindows batch {batch + 1} failed with {result.Error.Code}: {result.Error.Description}");
            }

            batchesExecuted++;
            totalClosed += result.Value.ClosedCount;

            if (result.Value.ClosedCount < _options.BatchSize)
            {
                break;
            }
        }

        activity?.SetTag("orbit.ordering.total_closed", totalClosed);
        activity?.SetTag("orbit.ordering.batches_executed", batchesExecuted);
        OrderTelemetry.CloseReturnWindowsJobCompleted(_logger, totalClosed, batchesExecuted);

        return new CloseReturnWindowsJobResult(totalClosed, batchesExecuted);
    }
}
