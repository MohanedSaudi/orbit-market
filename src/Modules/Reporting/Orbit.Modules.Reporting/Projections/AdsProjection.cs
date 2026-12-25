using System.Data.Common;

using Dapper;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Modules.Reporting.Projections;

internal sealed record DailyAdCampaignMetricsRow(
    DateOnly MetricDate,
    Guid StoreId,
    Guid CampaignId,
    string CurrencyCode,
    int ChargedClickCount,
    int InvalidClickCount,
    long SpendMinorUnits,
    long AttributedRevenueMinorUnits,
    int ActivationCount,
    int PauseCount,
    int BudgetExhaustedCount,
    string? LastStatus,
    string? LastPauseReason,
    string? LastInvalidReason,
    DateTimeOffset LastProjectedAt)
{
    public int TotalClicks => ChargedClickCount + InvalidClickCount;

    public decimal InvalidClickRate =>
        TotalClicks > 0 ? (decimal)InvalidClickCount / TotalClicks : 0m;

    public decimal Roas =>
        SpendMinorUnits > 0 ? (decimal)AttributedRevenueMinorUnits / SpendMinorUnits : 0m;
}

internal sealed record DailyAdPlacementExpiryRow(
    DateOnly MetricDate,
    Guid StoreId,
    int ExpiredCount,
    DateTimeOffset LastProjectedAt);

internal interface IDailyAdCampaignMetricsReader
{
    Task<ProjectionSnapshot<DailyAdCampaignMetricsRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        Guid? storeId,
        Guid? campaignId,
        CancellationToken cancellationToken);
}

internal interface IDailyAdPlacementExpiryReader
{
    Task<ProjectionSnapshot<DailyAdPlacementExpiryRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        Guid? storeId,
        CancellationToken cancellationToken);
}

internal sealed class DailyAdCampaignMetricsProjection : IDailyAdCampaignMetricsReader
{
    private const string ProjectionName = "daily_ad_campaign_metrics";

    private readonly IConsumerTransactionAccessor? _txAccessor;
    private readonly IDbConnectionFactory _connectionFactory;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public DailyAdCampaignMetricsProjection(
        IDbConnectionFactory connectionFactory,
        TimeProvider timeProvider,
        IConsumerTransactionAccessor? txAccessor = null)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _txAccessor = txAccessor;
    }

    private const string UpsertSql = """
        INSERT INTO reporting.daily_ad_campaign_metrics (
            metric_date, store_id, campaign_id, currency_code,
            charged_click_count, invalid_click_count, spend_minor_units, attributed_revenue_minor_units,
            activation_count, pause_count, budget_exhausted_count,
            last_status, last_pause_reason, last_invalid_reason, last_projected_at)
        VALUES (
            CAST(@MetricDate AS date), @StoreId, @CampaignId, @CurrencyCode,
            @ChargedClickDelta, @InvalidClickDelta, @SpendDelta, 0,
            @ActivationDelta, @PauseDelta, @BudgetExhaustedDelta,
            @LastStatus, @LastPauseReason, @LastInvalidReason, @LastProjectedAt)
        ON CONFLICT (metric_date, store_id, campaign_id) DO UPDATE SET
            currency_code = COALESCE(NULLIF(EXCLUDED.currency_code, ''), reporting.daily_ad_campaign_metrics.currency_code),
            charged_click_count = reporting.daily_ad_campaign_metrics.charged_click_count + EXCLUDED.charged_click_count,
            invalid_click_count = reporting.daily_ad_campaign_metrics.invalid_click_count + EXCLUDED.invalid_click_count,
            spend_minor_units = reporting.daily_ad_campaign_metrics.spend_minor_units + EXCLUDED.spend_minor_units,
            activation_count = reporting.daily_ad_campaign_metrics.activation_count + EXCLUDED.activation_count,
            pause_count = reporting.daily_ad_campaign_metrics.pause_count + EXCLUDED.pause_count,
            budget_exhausted_count = reporting.daily_ad_campaign_metrics.budget_exhausted_count + EXCLUDED.budget_exhausted_count,
            last_status = COALESCE(EXCLUDED.last_status, reporting.daily_ad_campaign_metrics.last_status),
            last_pause_reason = COALESCE(EXCLUDED.last_pause_reason, reporting.daily_ad_campaign_metrics.last_pause_reason),
            last_invalid_reason = COALESCE(EXCLUDED.last_invalid_reason, reporting.daily_ad_campaign_metrics.last_invalid_reason),
            last_projected_at = GREATEST(reporting.daily_ad_campaign_metrics.last_projected_at, EXCLUDED.last_projected_at);
        """;

    private const string SelectSql = """
        SELECT to_char(metric_date, 'YYYY-MM-DD') AS MetricDateText,
               store_id AS StoreId,
               campaign_id AS CampaignId,
               currency_code AS CurrencyCode,
               charged_click_count AS ChargedClickCount,
               invalid_click_count AS InvalidClickCount,
               spend_minor_units AS SpendMinorUnits,
               attributed_revenue_minor_units AS AttributedRevenueMinorUnits,
               activation_count AS ActivationCount,
               pause_count AS PauseCount,
               budget_exhausted_count AS BudgetExhaustedCount,
               last_status AS LastStatus,
               last_pause_reason AS LastPauseReason,
               last_invalid_reason AS LastInvalidReason,
               last_projected_at AS LastProjectedAt
        FROM reporting.daily_ad_campaign_metrics
        WHERE metric_date >= CAST(@FromDate AS date)
          AND metric_date <= CAST(@ToDate AS date)
          AND (@StoreId IS NULL OR store_id = @StoreId)
          AND (@CampaignId IS NULL OR campaign_id = @CampaignId)
        ORDER BY metric_date, store_id, campaign_id;
        """;

    public Task ApplyAdClickChargedAsync(
        DateTimeOffset occurredAt,
        Guid storeId,
        Guid campaignId,
        string currencyCode,
        long chargedAmountMinorUnits,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, storeId, campaignId, ReportingFreshness.NormalizeCurrency(currencyCode), 1, 0, chargedAmountMinorUnits, 0, 0, 0, null, null, null, eventType, cancellationToken);

    public Task ApplyInvalidClickDiscardedAsync(
        DateTimeOffset occurredAt,
        Guid storeId,
        Guid campaignId,
        string reason,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, storeId, campaignId, string.Empty, 0, 1, 0, 0, 0, 0, null, null, reason, eventType, cancellationToken);

    public Task ApplyCampaignActivatedAsync(
        DateTimeOffset occurredAt,
        Guid storeId,
        Guid campaignId,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, storeId, campaignId, string.Empty, 0, 0, 0, 1, 0, 0, "Active", null, null, eventType, cancellationToken);

    public Task ApplyCampaignPausedAsync(
        DateTimeOffset occurredAt,
        Guid storeId,
        Guid campaignId,
        string reason,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, storeId, campaignId, string.Empty, 0, 0, 0, 0, 1, 0, "Paused", reason, null, eventType, cancellationToken);

    public Task ApplyCampaignBudgetExhaustedAsync(
        DateTimeOffset occurredAt,
        Guid storeId,
        Guid campaignId,
        string currencyCode,
        string eventType,
        CancellationToken cancellationToken)
        => UpsertAsync(occurredAt, storeId, campaignId, ReportingFreshness.NormalizeCurrency(currencyCode), 0, 0, 0, 0, 0, 1, "BudgetExhausted", null, null, eventType, cancellationToken);

    public async Task<ProjectionSnapshot<DailyAdCampaignMetricsRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        Guid? storeId,
        Guid? campaignId,
        CancellationToken cancellationToken)
    {
        await using DbConnection conn = await _connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        IEnumerable<AdCampaignDbRow> dbRows = await conn.QueryAsync<AdCampaignDbRow>(
            new CommandDefinition(
                SelectSql,
                new
                {
                    FromDate = ReportingFreshness.FormatDate(fromDate),
                    ToDate = ReportingFreshness.FormatDate(toDate),
                    StoreId = storeId,
                    CampaignId = campaignId,
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        DailyAdCampaignMetricsRow[] rows =
        [
            .. dbRows.Select(r => new DailyAdCampaignMetricsRow(
                ReportingFreshness.ParseDate(r.MetricDateText),
                r.StoreId,
                r.CampaignId,
                r.CurrencyCode,
                r.ChargedClickCount,
                r.InvalidClickCount,
                r.SpendMinorUnits,
                r.AttributedRevenueMinorUnits,
                r.ActivationCount,
                r.PauseCount,
                r.BudgetExhaustedCount,
                r.LastStatus,
                r.LastPauseReason,
                r.LastInvalidReason,
                r.LastProjectedAt)),
        ];

        return ProjectionSnapshot<DailyAdCampaignMetricsRow>.Create(rows, r => r.LastProjectedAt, _timeProvider.GetUtcNow());
    }

    private async Task UpsertAsync(
        DateTimeOffset occurredAt,
        Guid storeId,
        Guid campaignId,
        string currencyCode,
        int chargedClickDelta,
        int invalidClickDelta,
        long spendDelta,
        int activationDelta,
        int pauseDelta,
        int budgetExhaustedDelta,
        string? lastStatus,
        string? lastPauseReason,
        string? lastInvalidReason,
        string eventType,
        CancellationToken cancellationToken)
    {
        IConsumerTransactionAccessor tx = _txAccessor
            ?? throw new InvalidOperationException("An active IConsumerTransactionAccessor is required for projection writes.");

        DateTimeOffset projectedAt = _timeProvider.GetUtcNow();
        await tx.ExecuteAsync(
            UpsertSql,
            new
            {
                MetricDate = ReportingFreshness.FormatUtcDate(occurredAt),
                StoreId = storeId,
                CampaignId = campaignId,
                CurrencyCode = currencyCode,
                ChargedClickDelta = chargedClickDelta,
                InvalidClickDelta = invalidClickDelta,
                SpendDelta = spendDelta,
                ActivationDelta = activationDelta,
                PauseDelta = pauseDelta,
                BudgetExhaustedDelta = budgetExhaustedDelta,
                LastStatus = lastStatus,
                LastPauseReason = lastPauseReason,
                LastInvalidReason = lastInvalidReason,
                LastProjectedAt = projectedAt,
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ReportingTelemetry.RecordApplied(ProjectionName, eventType, occurredAt, projectedAt);
    }

    private sealed class AdCampaignDbRow
    {
        public string MetricDateText { get; init; } = string.Empty;
        public Guid StoreId { get; init; }
        public Guid CampaignId { get; init; }
        public string CurrencyCode { get; init; } = string.Empty;
        public int ChargedClickCount { get; init; }
        public int InvalidClickCount { get; init; }
        public long SpendMinorUnits { get; init; }
        public long AttributedRevenueMinorUnits { get; init; }
        public int ActivationCount { get; init; }
        public int PauseCount { get; init; }
        public int BudgetExhaustedCount { get; init; }
        public string? LastStatus { get; init; }
        public string? LastPauseReason { get; init; }
        public string? LastInvalidReason { get; init; }
        public DateTimeOffset LastProjectedAt { get; init; }
    }
}

internal sealed class DailyAdPlacementExpiryProjection : IDailyAdPlacementExpiryReader
{
    private const string ProjectionName = "daily_ad_placement_expiries";

    private readonly IConsumerTransactionAccessor? _txAccessor;
    private readonly IDbConnectionFactory _connectionFactory;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public DailyAdPlacementExpiryProjection(
        IDbConnectionFactory connectionFactory,
        TimeProvider timeProvider,
        IConsumerTransactionAccessor? txAccessor = null)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _txAccessor = txAccessor;
    }

    private const string UpsertSql = """
        INSERT INTO reporting.daily_ad_placement_expiries (
            metric_date, store_id, expired_count, last_projected_at)
        VALUES (
            CAST(@MetricDate AS date), @StoreId, 1, @LastProjectedAt)
        ON CONFLICT (metric_date, store_id) DO UPDATE SET
            expired_count = reporting.daily_ad_placement_expiries.expired_count + 1,
            last_projected_at = GREATEST(reporting.daily_ad_placement_expiries.last_projected_at, EXCLUDED.last_projected_at);
        """;

    private const string SelectSql = """
        SELECT to_char(metric_date, 'YYYY-MM-DD') AS MetricDateText,
               store_id AS StoreId,
               expired_count AS ExpiredCount,
               last_projected_at AS LastProjectedAt
        FROM reporting.daily_ad_placement_expiries
        WHERE metric_date >= CAST(@FromDate AS date)
          AND metric_date <= CAST(@ToDate AS date)
          AND (@StoreId IS NULL OR store_id = @StoreId)
        ORDER BY metric_date, store_id;
        """;

    public async Task ApplyPlacementExpiredAsync(
        DateTimeOffset occurredAt,
        Guid storeId,
        string eventType,
        CancellationToken cancellationToken)
    {
        IConsumerTransactionAccessor tx = _txAccessor
            ?? throw new InvalidOperationException("An active IConsumerTransactionAccessor is required for projection writes.");

        DateTimeOffset projectedAt = _timeProvider.GetUtcNow();
        await tx.ExecuteAsync(
            UpsertSql,
            new
            {
                MetricDate = ReportingFreshness.FormatUtcDate(occurredAt),
                StoreId = storeId,
                LastProjectedAt = projectedAt,
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ReportingTelemetry.RecordApplied(ProjectionName, eventType, occurredAt, projectedAt);
    }

    public async Task<ProjectionSnapshot<DailyAdPlacementExpiryRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        Guid? storeId,
        CancellationToken cancellationToken)
    {
        await using DbConnection conn = await _connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        IEnumerable<ExpiryDbRow> dbRows = await conn.QueryAsync<ExpiryDbRow>(
            new CommandDefinition(
                SelectSql,
                new
                {
                    FromDate = ReportingFreshness.FormatDate(fromDate),
                    ToDate = ReportingFreshness.FormatDate(toDate),
                    StoreId = storeId,
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        DailyAdPlacementExpiryRow[] rows =
        [
            .. dbRows.Select(r => new DailyAdPlacementExpiryRow(
                ReportingFreshness.ParseDate(r.MetricDateText),
                r.StoreId,
                r.ExpiredCount,
                r.LastProjectedAt)),
        ];

        return ProjectionSnapshot<DailyAdPlacementExpiryRow>.Create(rows, r => r.LastProjectedAt, _timeProvider.GetUtcNow());
    }

    private sealed class ExpiryDbRow
    {
        public string MetricDateText { get; init; } = string.Empty;
        public Guid StoreId { get; init; }
        public int ExpiredCount { get; init; }
        public DateTimeOffset LastProjectedAt { get; init; }
    }
}
