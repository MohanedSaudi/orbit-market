using System.Data;
using System.Data.Common;
using System.Diagnostics;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Infrastructure.Persistence;

namespace Orbit.Modules.Ads.Infrastructure.Jobs;

public sealed class AdSpendSettlementOptions
{
    public const string DefaultCronExpression = "0 * * * *";
    public const int MaxCampaignsPerBatch = 500;
    public const int MaxClicksPerCampaignBatch = 10_000;

    public int CampaignsPerBatch { get; init; } = 100;

    public int ClicksPerCampaignBatch { get; init; } = MaxClicksPerCampaignBatch;

    public int MaxBatchesPerRun { get; init; } = 50;

    public string CronExpression { get; init; } = DefaultCronExpression;

    public void Validate()
    {
        if (CampaignsPerBatch is < 1 or > MaxCampaignsPerBatch)
        {
            throw new ArgumentOutOfRangeException(
                nameof(CampaignsPerBatch),
                $"CampaignsPerBatch must be between 1 and {MaxCampaignsPerBatch}.");
        }

        if (ClicksPerCampaignBatch is < 1 or > MaxClicksPerCampaignBatch)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ClicksPerCampaignBatch),
                $"ClicksPerCampaignBatch must be between 1 and {MaxClicksPerCampaignBatch}.");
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

public sealed record AdSpendSettlementJobResult(
    int BatchesSettled,
    int ClicksSettled,
    long TotalAmountMinorUnits);

/// <summary>
/// Hangfire-schedulable hourly rollup job (AR-07) that atomically claims unsettled valid
/// <c>ads.ad_clicks</c> rows per campaign and emits one batched <c>AdSpendSettled</c> outbox event
/// per campaign so Payments avoids a per-click double-entry ledger write storm.
/// </summary>
public sealed class AdSpendSettlementJob
{
    public const string JobId = "ads-settle-ad-spend";
    public const string DefaultCronExpression = AdSpendSettlementOptions.DefaultCronExpression;

    internal const string SelectPendingGroupsSql = """
        SELECT DISTINCT campaign_id AS CampaignId,
                        store_id AS StoreId,
                        charged_currency AS CurrencyCode
        FROM ads.ad_clicks
        WHERE validity = 'Valid'
          AND settlement_batch_id IS NULL
          AND occurred_at <= @AsOfUtc
        ORDER BY campaign_id ASC
        LIMIT @BatchSize;
        """;

    internal const string ClaimAndRollupGroupSql = """
        WITH claimed AS (
            SELECT id, charged_amount_minor_units, occurred_at
            FROM ads.ad_clicks
            WHERE campaign_id = @CampaignId
              AND store_id = @StoreId
              AND charged_currency = @CurrencyCode
              AND validity = 'Valid'
              AND settlement_batch_id IS NULL
              AND occurred_at <= @AsOfUtc
            ORDER BY occurred_at ASC, id ASC
            LIMIT @MaxClicksPerBatch
            FOR UPDATE SKIP LOCKED
        ),
        updated AS (
            UPDATE ads.ad_clicks c
            SET settlement_batch_id = @SettlementBatchId,
                settled_at = @SettledAt
            FROM claimed
            WHERE c.id = claimed.id
            RETURNING claimed.charged_amount_minor_units AS amount_minor_units,
                      claimed.occurred_at AS occurred_at
        )
        SELECT COUNT(*)::int AS ClickCount,
               COALESCE(SUM(amount_minor_units), 0)::bigint AS TotalAmountMinorUnits,
               MIN(occurred_at) AS PeriodStartsAt,
               MAX(occurred_at) AS PeriodEndsAt
        FROM updated;
        """;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AdSpendSettlementOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AdSpendSettlementJob> _logger;

    public AdSpendSettlementJob(
        IServiceScopeFactory scopeFactory,
        AdSpendSettlementOptions options,
        TimeProvider timeProvider,
        ILogger<AdSpendSettlementJob> logger)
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

    public async Task<AdSpendSettlementJobResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset asOfUtc = _timeProvider.GetUtcNow().ToUniversalTime();

        using Activity? activity = AdsTelemetry.ActivitySource.StartActivity("ads.jobs.settle_ad_spend");
        activity?.SetTag("orbit.job.name", JobId);

        int batchesSettled = 0;
        int clicksSettled = 0;
        long totalAmountMinorUnits = 0;

        for (int run = 0; run < _options.MaxBatchesPerRun; run++)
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
            List<PendingGroupRow> groups =
            [
                .. await connection.QueryAsync<PendingGroupRow>(
                    new CommandDefinition(
                        commandText: SelectPendingGroupsSql,
                        parameters: new
                        {
                            AsOfUtc = asOfUtc,
                            BatchSize = _options.CampaignsPerBatch,
                        },
                        transaction: dbTx,
                        cancellationToken: cancellationToken)).ConfigureAwait(false),
            ];

            if (groups.Count == 0)
            {
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                break;
            }

            int settledInTx = 0;
            bool anyGroupHitClickCap = false;

            foreach (PendingGroupRow group in groups)
            {
                Guid settlementBatchId = Guid.CreateVersion7(asOfUtc);
                RollupSummaryRow? summary = await connection.QuerySingleOrDefaultAsync<RollupSummaryRow>(
                    new CommandDefinition(
                        commandText: ClaimAndRollupGroupSql,
                        parameters: new
                        {
                            group.CampaignId,
                            group.StoreId,
                            group.CurrencyCode,
                            AsOfUtc = asOfUtc,
                            MaxClicksPerBatch = _options.ClicksPerCampaignBatch,
                            SettlementBatchId = settlementBatchId,
                            SettledAt = asOfUtc,
                        },
                        transaction: dbTx,
                        cancellationToken: cancellationToken)).ConfigureAwait(false);

                if (summary is null || summary.ClickCount <= 0 || summary.TotalAmountMinorUnits <= 0)
                {
                    continue;
                }

                if (summary.ClickCount >= _options.ClicksPerCampaignBatch)
                {
                    anyGroupHitClickCap = true;
                }

                Currency currency = Currency.FromCode(group.CurrencyCode).Value;
                Money totalMoney = Money.FromMinorUnits(summary.TotalAmountMinorUnits, currency).Value;

                outboxWriter.EnqueueAdSpendSettled(
                    settlementBatchId,
                    CampaignId.From(group.CampaignId),
                    group.StoreId,
                    summary.ClickCount,
                    totalMoney,
                    summary.PeriodStartsAt!.Value,
                    summary.PeriodEndsAt!.Value,
                    asOfUtc);

                settledInTx++;
                batchesSettled++;
                clicksSettled += summary.ClickCount;
                totalAmountMinorUnits += summary.TotalAmountMinorUnits;
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

            if (settledInTx > 0)
            {
                AdsTelemetry.SpendSettlementBatches.Add(settledInTx);
            }

            if (settledInTx == 0 || (groups.Count < _options.CampaignsPerBatch && !anyGroupHitClickCap))
            {
                break;
            }
        }

        activity?.SetTag("orbit.ads.batches_settled", batchesSettled);
        activity?.SetTag("orbit.ads.clicks_settled", clicksSettled);
        activity?.SetTag("orbit.ads.total_settled_minor_units", totalAmountMinorUnits);
        AdsTelemetry.AdSpendSettlementJobCompleted(_logger, batchesSettled, clicksSettled, totalAmountMinorUnits);

        return new AdSpendSettlementJobResult(batchesSettled, clicksSettled, totalAmountMinorUnits);
    }

    private sealed class PendingGroupRow
    {
        public Guid CampaignId { get; init; }

        public Guid StoreId { get; init; }

        public string CurrencyCode { get; init; } = string.Empty;
    }

    private sealed class RollupSummaryRow
    {
        public int ClickCount { get; init; }

        public long TotalAmountMinorUnits { get; init; }

        public DateTimeOffset? PeriodStartsAt { get; init; }

        public DateTimeOffset? PeriodEndsAt { get; init; }
    }
}
