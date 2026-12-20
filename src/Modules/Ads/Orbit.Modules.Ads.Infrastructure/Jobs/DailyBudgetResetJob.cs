using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Infrastructure.Jobs;

public sealed class DailyBudgetResetOptions
{
    public const string DefaultCronExpression = "0 0 * * *";
    public const int MaxBatchSize = 1000;

    public int BatchSize { get; init; } = 200;

    public int MaxBatchesPerRun { get; init; } = 50;

    public string CronExpression { get; init; } = DefaultCronExpression;

    public void Validate()
    {
        if (BatchSize is < 1 or > MaxBatchSize)
        {
            throw new ArgumentOutOfRangeException(nameof(BatchSize), $"BatchSize must be between 1 and {MaxBatchSize}.");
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

public sealed record DailyBudgetResetJobResult(int TotalReset, int Reactivated, int BatchesExecuted);

/// <summary>
/// Hangfire-schedulable recurring job that resets campaign daily spend counters in bounded
/// <c>FOR UPDATE SKIP LOCKED</c> batches and reactivates budget-exhausted campaigns.
/// </summary>
public sealed class DailyBudgetResetJob
{
    public const string JobId = "ads-daily-budget-reset";
    public const string DefaultCronExpression = DailyBudgetResetOptions.DefaultCronExpression;

    internal const string ResetBatchSql = """
        WITH batch AS (
            SELECT id, status AS previous_status
            FROM ads.campaigns
            WHERE status <> 'Ended'
              AND daily_budget_date < @TargetDate
            ORDER BY id ASC
            LIMIT @BatchSize
            FOR UPDATE SKIP LOCKED
        )
        UPDATE ads.campaigns c
        SET daily_budget_spent_minor_units = 0,
            daily_budget_date = @TargetDate,
            status = CASE
                WHEN batch.previous_status = 'BudgetExhausted' THEN 'Active'
                ELSE c.status
            END,
            updated_at = @UpdatedAt
        FROM batch
        WHERE c.id = batch.id
        RETURNING c.id AS CampaignId,
                  c.store_id AS StoreId,
                  (batch.previous_status = 'BudgetExhausted') AS WasReactivated;
        """;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly DailyBudgetResetOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<DailyBudgetResetJob> _logger;

    public DailyBudgetResetJob(
        IServiceScopeFactory scopeFactory,
        DailyBudgetResetOptions options,
        TimeProvider timeProvider,
        ILogger<DailyBudgetResetJob> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _scopeFactory = scopeFactory;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<DailyBudgetResetJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateOnly targetDate = DateOnly.FromDateTime(now.UtcDateTime);

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.jobs.daily_budget_reset");
        activity?.SetTag("orbit.job.name", JobId);
        activity?.SetTag("orbit.ads.target_date", targetDate.ToString("O", CultureInfo.InvariantCulture));

        int totalReset = 0;
        int reactivated = 0;
        int batchesExecuted = 0;

        for (int batch = 0; batch < _options.MaxBatchesPerRun; batch++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            AdsDbContext dbContext = scope.ServiceProvider.GetRequiredService<AdsDbContext>();
            IAdsUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IAdsUnitOfWork>();
            IAdsOutboxWriter outboxWriter = scope.ServiceProvider.GetRequiredService<IAdsOutboxWriter>();

            await using IUnitOfWorkTransaction tx = await unitOfWork
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            DbConnection connection = dbContext.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            }

            DbTransaction? dbTx = dbContext.Database.CurrentTransaction?.GetDbTransaction();
            List<ResetRow> rows =
            [
                .. await connection.QueryAsync<ResetRow>(
                    new CommandDefinition(
                        commandText: ResetBatchSql,
                        parameters: new
                        {
                            TargetDate = targetDate,
                            BatchSize = _options.BatchSize,
                            UpdatedAt = now.ToUniversalTime(),
                        },
                        transaction: dbTx,
                        cancellationToken: cancellationToken)).ConfigureAwait(false),
            ];

            if (rows.Count == 0)
            {
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                break;
            }

            int batchReactivated = 0;
            foreach (ResetRow row in rows)
            {
                if (row.WasReactivated)
                {
                    batchReactivated++;
                    outboxWriter.EnqueueCampaignActivated(CampaignId.From(row.CampaignId), row.StoreId, now);
                }
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

            batchesExecuted++;
            totalReset += rows.Count;
            reactivated += batchReactivated;
            AdsTelemetry.DailyBudgetsReset.Add(rows.Count);

            if (rows.Count < _options.BatchSize)
            {
                break;
            }
        }

        activity?.SetTag("orbit.ads.total_reset", totalReset);
        activity?.SetTag("orbit.ads.reactivated", reactivated);
        AdsTelemetry.DailyBudgetResetJobCompleted(_logger, targetDate, totalReset, reactivated, batchesExecuted);

        return new DailyBudgetResetJobResult(totalReset, reactivated, batchesExecuted);
    }

    private sealed class ResetRow
    {
        public Guid CampaignId { get; init; }

        public Guid StoreId { get; init; }

        public bool WasReactivated { get; init; }
    }
}
