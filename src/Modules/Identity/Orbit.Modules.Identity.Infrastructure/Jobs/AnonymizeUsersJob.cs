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
using Orbit.Modules.Identity.Application.Observability;
using Orbit.Modules.Identity.Application.UserProfiles.AnonymizeUser;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Infrastructure.Persistence;

namespace Orbit.Modules.Identity.Infrastructure.Jobs;

public sealed class AnonymizeUsersOptions
{
    public const string SectionName = "Identity:AnonymizeUsers";
    public const string DefaultCronExpression = "*/15 * * * *";

    public int BatchSize { get; init; } = 100;

    public int MaxBatchesPerRun { get; init; } = 50;

    public string CronExpression { get; init; } = DefaultCronExpression;

    public void Validate()
    {
        if (BatchSize is < 1 or > AnonymizeDueUsersCommandValidator.MaxBatchSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BatchSize),
                $"BatchSize must be between 1 and {AnonymizeDueUsersCommandValidator.MaxBatchSize}.");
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

public sealed record AnonymizeUsersJobResult(
    int TotalAnonymized,
    int BatchesExecuted);

internal interface IAnonymizeUsersSqlSession
{
    bool HasActiveTransaction { get; }

    Task<IReadOnlyList<Guid>> LockDueUserIdsAsync(
        string sql,
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken);
}

internal sealed class EfCoreAnonymizeUsersSqlSession(
    IdentityDbContext dbContext) : IAnonymizeUsersSqlSession
{
    public bool HasActiveTransaction => dbContext.Database.CurrentTransaction is not null;

    public async Task<IReadOnlyList<Guid>> LockDueUserIdsAsync(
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
}

internal sealed class PostgresAnonymizeUsersBatchClaimer(
    IAnonymizeUsersSqlSession sqlSession) : IAnonymizeUsersBatchClaimer
{
    internal const string ClaimDueUsersSql = """
        SELECT id
        FROM "identity".user_profiles
        WHERE status = 'PendingDeletion'
          AND deletion_grace_ends_at IS NOT NULL
          AND deletion_grace_ends_at <= @AsOfUtc
        ORDER BY deletion_grace_ends_at ASC, id ASC
        LIMIT @BatchSize
        FOR UPDATE SKIP LOCKED;
        """;

    public async Task<IReadOnlyList<UserId>> ClaimDueUserIdsAsync(
        DateTimeOffset asOfUtc,
        int batchSize,
        CancellationToken cancellationToken)
    {
        if (!sqlSession.HasActiveTransaction)
        {
            throw new InvalidOperationException(
                "An active database transaction is required to hold FOR UPDATE SKIP LOCKED user profile locks.");
        }

        IReadOnlyList<Guid> lockedRawIds = await sqlSession
            .LockDueUserIdsAsync(ClaimDueUsersSql, asOfUtc, batchSize, cancellationToken)
            .ConfigureAwait(false);

        return lockedRawIds.Count == 0 ? [] : [.. lockedRawIds.Select(UserId.From)];
    }
}

/// <summary>
/// Hangfire-schedulable recurring job that anonymizes <c>PendingDeletion</c> user profiles whose
/// 30-day grace period has elapsed via <see cref="TimeProvider"/>, revokes active sessions in Redis
/// synchronously, and emits <c>UserAnonymized</c> via the transactional outbox. Per AR-04, never exposed over HTTP.
/// </summary>
public sealed class AnonymizeUsersJob
{
    public const string JobId = "identity-anonymize-users";

    public const string DefaultCronExpression = AnonymizeUsersOptions.DefaultCronExpression;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AnonymizeUsersOptions _options;
    private readonly ILogger<AnonymizeUsersJob> _logger;

    public AnonymizeUsersJob(
        IServiceScopeFactory scopeFactory,
        AnonymizeUsersOptions options,
        ILogger<AnonymizeUsersJob> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    public async Task<AnonymizeUsersJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        using Activity? activity = IdentityTelemetry.ActivitySource.StartActivity("identity.jobs.anonymize_users");
        activity?.SetTag("orbit.job.name", JobId);
        activity?.SetTag("orbit.identity.batch_size", _options.BatchSize);

        int totalAnonymized = 0;
        int batchesExecuted = 0;

        for (int batch = 0; batch < _options.MaxBatchesPerRun; batch++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            Result<AnonymizeDueUsersResult> result = await dispatcher
                .SendAsync(new AnonymizeDueUsersCommand(_options.BatchSize), cancellationToken)
                .ConfigureAwait(false);

            if (result.IsFailure)
            {
                activity?.SetStatus(ActivityStatusCode.Error, result.Error.Code);
                throw new InvalidOperationException(
                    $"AnonymizeUsers batch {batch + 1} failed with {result.Error.Code}: {result.Error.Description}");
            }

            batchesExecuted++;
            totalAnonymized += result.Value.AnonymizedCount;

            if (result.Value.AnonymizedCount < _options.BatchSize)
            {
                break;
            }
        }

        activity?.SetTag("orbit.identity.total_anonymized", totalAnonymized);
        activity?.SetTag("orbit.identity.batches_executed", batchesExecuted);
        IdentityLog.AnonymizeUsersJobCompleted(_logger, totalAnonymized, batchesExecuted);

        return new AnonymizeUsersJobResult(totalAnonymized, batchesExecuted);
    }
}
