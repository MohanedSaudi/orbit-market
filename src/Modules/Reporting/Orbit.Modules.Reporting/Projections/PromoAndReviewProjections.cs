using System.Data.Common;

using Dapper;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Modules.Reporting.Projections;

internal sealed record DailyPromoRedemptionRow(
    DateOnly MetricDate,
    Guid StoreId,
    string CouponCode,
    string CurrencyCode,
    int RedemptionCount,
    long TotalDiscountMinorUnits,
    DateTimeOffset LastProjectedAt);

internal sealed record DailyReviewSummaryRow(
    DateOnly MetricDate,
    Guid StoreId,
    int PublishedCount,
    int RatingSum,
    DateTimeOffset LastProjectedAt);

internal interface IDailyPromoRedemptionReader
{
    Task<ProjectionSnapshot<DailyPromoRedemptionRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        Guid? storeId,
        CancellationToken cancellationToken);
}

internal interface IDailyReviewSummaryReader
{
    Task<ProjectionSnapshot<DailyReviewSummaryRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        Guid? storeId,
        CancellationToken cancellationToken);
}

internal sealed class DailyPromoRedemptionProjection : IDailyPromoRedemptionReader
{
    private const string ProjectionName = "daily_promo_redemptions";

    private readonly IConsumerTransactionAccessor? _txAccessor;
    private readonly IDbConnectionFactory _connectionFactory;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public DailyPromoRedemptionProjection(
        IDbConnectionFactory connectionFactory,
        TimeProvider timeProvider,
        IConsumerTransactionAccessor? txAccessor = null)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _txAccessor = txAccessor;
    }

    private const string UpsertSql = """
        INSERT INTO reporting.daily_promo_redemptions (
            metric_date, store_id, coupon_code, currency_code,
            redemption_count, total_discount_minor_units, last_projected_at)
        VALUES (
            CAST(@MetricDate AS date), @StoreId, @CouponCode, @CurrencyCode,
            1, @DiscountDelta, @LastProjectedAt)
        ON CONFLICT (metric_date, store_id, coupon_code, currency_code) DO UPDATE SET
            redemption_count = reporting.daily_promo_redemptions.redemption_count + 1,
            total_discount_minor_units = reporting.daily_promo_redemptions.total_discount_minor_units + EXCLUDED.total_discount_minor_units,
            last_projected_at = GREATEST(reporting.daily_promo_redemptions.last_projected_at, EXCLUDED.last_projected_at);
        """;

    private const string SelectSql = """
        SELECT to_char(metric_date, 'YYYY-MM-DD') AS MetricDateText,
               store_id AS StoreId,
               coupon_code AS CouponCode,
               currency_code AS CurrencyCode,
               redemption_count AS RedemptionCount,
               total_discount_minor_units AS TotalDiscountMinorUnits,
               last_projected_at AS LastProjectedAt
        FROM reporting.daily_promo_redemptions
        WHERE metric_date >= CAST(@FromDate AS date)
          AND metric_date <= CAST(@ToDate AS date)
          AND (@StoreId IS NULL OR store_id = @StoreId)
        ORDER BY metric_date, store_id, coupon_code;
        """;

    public async Task ApplyCouponRedeemedAsync(
        DateTimeOffset occurredAt,
        Guid storeId,
        string couponCode,
        string currencyCode,
        long discountAmountMinorUnits,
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
                CouponCode = couponCode.Trim().ToUpperInvariant(),
                CurrencyCode = ReportingFreshness.NormalizeCurrency(currencyCode),
                DiscountDelta = discountAmountMinorUnits,
                LastProjectedAt = projectedAt,
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ReportingTelemetry.RecordApplied(ProjectionName, eventType, occurredAt, projectedAt);
    }

    public async Task<ProjectionSnapshot<DailyPromoRedemptionRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        Guid? storeId,
        CancellationToken cancellationToken)
    {
        await using DbConnection conn = await _connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        IEnumerable<PromoDbRow> dbRows = await conn.QueryAsync<PromoDbRow>(
            new CommandDefinition(
                SelectSql,
                new
                {
                    FromDate = ReportingFreshness.FormatDate(fromDate),
                    ToDate = ReportingFreshness.FormatDate(toDate),
                    StoreId = storeId,
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        DailyPromoRedemptionRow[] rows =
        [
            .. dbRows.Select(r => new DailyPromoRedemptionRow(
                ReportingFreshness.ParseDate(r.MetricDateText),
                r.StoreId,
                r.CouponCode,
                r.CurrencyCode,
                r.RedemptionCount,
                r.TotalDiscountMinorUnits,
                r.LastProjectedAt)),
        ];

        return ProjectionSnapshot<DailyPromoRedemptionRow>.Create(rows, r => r.LastProjectedAt, _timeProvider.GetUtcNow());
    }

    private sealed class PromoDbRow
    {
        public string MetricDateText { get; init; } = string.Empty;
        public Guid StoreId { get; init; }
        public string CouponCode { get; init; } = string.Empty;
        public string CurrencyCode { get; init; } = string.Empty;
        public int RedemptionCount { get; init; }
        public long TotalDiscountMinorUnits { get; init; }
        public DateTimeOffset LastProjectedAt { get; init; }
    }
}

internal sealed class DailyReviewSummaryProjection : IDailyReviewSummaryReader
{
    private const string ProjectionName = "daily_review_summaries";

    private readonly IConsumerTransactionAccessor? _txAccessor;
    private readonly IDbConnectionFactory _connectionFactory;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public DailyReviewSummaryProjection(
        IDbConnectionFactory connectionFactory,
        TimeProvider timeProvider,
        IConsumerTransactionAccessor? txAccessor = null)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _txAccessor = txAccessor;
    }

    private const string UpsertSql = """
        INSERT INTO reporting.daily_review_summaries (
            metric_date, store_id, published_count, rating_sum, last_projected_at)
        VALUES (
            CAST(@MetricDate AS date), @StoreId, 1, @RatingDelta, @LastProjectedAt)
        ON CONFLICT (metric_date, store_id) DO UPDATE SET
            published_count = reporting.daily_review_summaries.published_count + 1,
            rating_sum = reporting.daily_review_summaries.rating_sum + EXCLUDED.rating_sum,
            last_projected_at = GREATEST(reporting.daily_review_summaries.last_projected_at, EXCLUDED.last_projected_at);
        """;

    private const string SelectSql = """
        SELECT to_char(metric_date, 'YYYY-MM-DD') AS MetricDateText,
               store_id AS StoreId,
               published_count AS PublishedCount,
               rating_sum AS RatingSum,
               last_projected_at AS LastProjectedAt
        FROM reporting.daily_review_summaries
        WHERE metric_date >= CAST(@FromDate AS date)
          AND metric_date <= CAST(@ToDate AS date)
          AND (@StoreId IS NULL OR store_id = @StoreId)
        ORDER BY metric_date, store_id;
        """;

    public async Task ApplyReviewPublishedAsync(
        DateTimeOffset occurredAt,
        Guid storeId,
        int rating,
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
                RatingDelta = rating,
                LastProjectedAt = projectedAt,
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ReportingTelemetry.RecordApplied(ProjectionName, eventType, occurredAt, projectedAt);
    }

    public async Task<ProjectionSnapshot<DailyReviewSummaryRow>> GetRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        Guid? storeId,
        CancellationToken cancellationToken)
    {
        await using DbConnection conn = await _connectionFactory.OpenReadConnectionAsync(cancellationToken).ConfigureAwait(false);
        IEnumerable<ReviewDbRow> dbRows = await conn.QueryAsync<ReviewDbRow>(
            new CommandDefinition(
                SelectSql,
                new
                {
                    FromDate = ReportingFreshness.FormatDate(fromDate),
                    ToDate = ReportingFreshness.FormatDate(toDate),
                    StoreId = storeId,
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);

        DailyReviewSummaryRow[] rows =
        [
            .. dbRows.Select(r => new DailyReviewSummaryRow(
                ReportingFreshness.ParseDate(r.MetricDateText),
                r.StoreId,
                r.PublishedCount,
                r.RatingSum,
                r.LastProjectedAt)),
        ];

        return ProjectionSnapshot<DailyReviewSummaryRow>.Create(rows, r => r.LastProjectedAt, _timeProvider.GetUtcNow());
    }

    private sealed class ReviewDbRow
    {
        public string MetricDateText { get; init; } = string.Empty;
        public Guid StoreId { get; init; }
        public int PublishedCount { get; init; }
        public int RatingSum { get; init; }
        public DateTimeOffset LastProjectedAt { get; init; }
    }
}
