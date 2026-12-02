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
using Orbit.Modules.Ordering.Application.Carts;
using Orbit.Modules.Ordering.Application.Carts.ExpireCarts;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Infrastructure.Persistence;

namespace Orbit.Modules.Ordering.Infrastructure.Jobs;

public sealed class ExpireCartsOptions
{
    public const string DefaultCronExpression = "*/15 * * * *";

    public int BatchSize { get; init; } = 100;

    public int MaxBatchesPerRun { get; init; } = 50;

    public string CronExpression { get; init; } = DefaultCronExpression;

    public void Validate()
    {
        if (BatchSize is < 1 or > ExpireCartsCommandValidator.MaxBatchSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BatchSize),
                $"BatchSize must be between 1 and {ExpireCartsCommandValidator.MaxBatchSize}.");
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

public sealed record ExpireCartsJobResult(
    int TotalExpired,
    int BatchesExecuted);

internal interface IExpiredCartSqlSession
{
    bool HasActiveTransaction { get; }

    Task<IReadOnlyList<Guid>> LockExpiredCartIdsAsync(
        string sql,
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<Cart>> LoadByIdsAsync(
        IReadOnlyCollection<CartId> cartIds,
        CancellationToken cancellationToken);
}

internal sealed class EfCoreExpiredCartSqlSession(
    OrderingDbContext dbContext) : IExpiredCartSqlSession
{
    public bool HasActiveTransaction => dbContext.Database.CurrentTransaction is not null;

    public async Task<IReadOnlyList<Guid>> LockExpiredCartIdsAsync(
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

    public async Task<IReadOnlyList<Cart>> LoadByIdsAsync(
        IReadOnlyCollection<CartId> cartIds,
        CancellationToken cancellationToken)
    {
        if (cartIds.Count == 0)
        {
            return [];
        }

        return await dbContext.Carts
            .Where(c => cartIds.Contains(c.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}

internal sealed class PostgresExpiredCartBatchClaimer(
    IExpiredCartSqlSession sqlSession) : IExpiredCartBatchClaimer
{
    internal const string ClaimExpiredBatchSql = """
        SELECT id
        FROM ordering.carts
        WHERE status = 'Active'
          AND expires_at <= @AsOfUtc
        ORDER BY expires_at ASC, id ASC
        LIMIT @BatchSize
        FOR UPDATE SKIP LOCKED;
        """;

    public async Task<IReadOnlyList<Cart>> ClaimExpiredBatchAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        if (!sqlSession.HasActiveTransaction)
        {
            throw new InvalidOperationException(
                "An active database transaction is required to hold FOR UPDATE SKIP LOCKED cart locks.");
        }

        IReadOnlyList<Guid> lockedRawIds = await sqlSession
            .LockExpiredCartIdsAsync(ClaimExpiredBatchSql, asOfUtc, batchSize, cancellationToken)
            .ConfigureAwait(false);

        if (lockedRawIds.Count == 0)
        {
            return [];
        }

        CartId[] lockedIds = [.. lockedRawIds.Select(CartId.From)];
        IReadOnlyList<Cart> loaded = await sqlSession
            .LoadByIdsAsync(lockedIds, cancellationToken)
            .ConfigureAwait(false);

        Dictionary<CartId, Cart> byId = loaded.ToDictionary(static c => c.Id);
        List<Cart> ordered = new(loaded.Count);
        foreach (CartId id in lockedIds)
        {
            if (byId.TryGetValue(id, out Cart? cart))
            {
                ordered.Add(cart);
            }
        }

        return ordered;
    }
}

/// <summary>
/// Hangfire-schedulable recurring job that transitions stale active carts past <c>expires_at</c>
/// to <c>Expired</c> in bounded <c>FOR UPDATE SKIP LOCKED</c> batches. Per AR-04, never exposed over HTTP.
/// </summary>
public sealed class ExpireCartsJob
{
    public const string JobId = "ordering-expire-carts";

    public const string DefaultCronExpression = ExpireCartsOptions.DefaultCronExpression;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ExpireCartsOptions _options;
    private readonly ILogger<ExpireCartsJob> _logger;

    public ExpireCartsJob(
        IServiceScopeFactory scopeFactory,
        ExpireCartsOptions options,
        ILogger<ExpireCartsJob> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    public async Task<ExpireCartsJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        using Activity? activity = CartTelemetry.ActivitySource.StartActivity("ordering.jobs.expire_carts");
        activity?.SetTag("orbit.job.name", JobId);
        activity?.SetTag("orbit.ordering.batch_size", _options.BatchSize);

        int totalExpired = 0;
        int batchesExecuted = 0;

        for (int batch = 0; batch < _options.MaxBatchesPerRun; batch++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            Result<ExpireCartsResult> result = await dispatcher
                .SendAsync(new ExpireCartsCommand(_options.BatchSize), cancellationToken)
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                activity?.SetStatus(ActivityStatusCode.Error, result.Error.Code);
                throw new InvalidOperationException(
                    $"ExpireCarts batch {batch + 1} failed with {result.Error.Code}: {result.Error.Description}");
            }

            batchesExecuted++;
            totalExpired += result.Value.ExpiredCount;

            if (result.Value.ExpiredCount < _options.BatchSize)
            {
                break;
            }
        }

        activity?.SetTag("orbit.ordering.total_expired", totalExpired);
        activity?.SetTag("orbit.ordering.batches_executed", batchesExecuted);
        CartTelemetry.ExpireCartsJobCompleted(_logger, totalExpired, batchesExecuted);

        return new ExpireCartsJobResult(totalExpired, batchesExecuted);
    }
}
