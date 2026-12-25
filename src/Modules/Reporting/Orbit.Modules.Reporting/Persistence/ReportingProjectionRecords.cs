using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Orbit.Modules.Reporting.Persistence;

internal sealed class DailyVendorSalesRecord
{
    public DateOnly SaleDate { get; set; }
    public Guid VendorId { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public int CompletedOrderCount { get; set; }
    public int CancelledOrderCount { get; set; }
    public long GrossSalesMinorUnits { get; set; }
    public long CancelledMinorUnits { get; set; }
    public long CommissionMinorUnits { get; set; }
    public long EscrowReleasedMinorUnits { get; set; }
    public DateTimeOffset LastProjectedAt { get; set; }
}

internal sealed class DailyFunnelRecord
{
    public DateOnly MetricDate { get; set; }
    public int CheckoutsStarted { get; set; }
    public int OrderGroupsPlaced { get; set; }
    public int PaymentsCaptured { get; set; }
    public int OrdersCompleted { get; set; }
    public int OrdersCancelled { get; set; }
    public DateTimeOffset LastProjectedAt { get; set; }
}

internal sealed class DailyGmvRecord
{
    public DateOnly MetricDate { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public int OrderGroupCount { get; set; }
    public long PlacedGmvMinorUnits { get; set; }
    public long CapturedGmvMinorUnits { get; set; }
    public long RefundedMinorUnits { get; set; }
    public DateTimeOffset LastProjectedAt { get; set; }
}

internal sealed class DailyTakeRateRecord
{
    public DateOnly MetricDate { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public long CapturedGmvMinorUnits { get; set; }
    public long RefundedMinorUnits { get; set; }
    public long CommissionMinorUnits { get; set; }
    public long EscrowReleasedMinorUnits { get; set; }
    public DateTimeOffset LastProjectedAt { get; set; }
}

internal sealed class DailyPromoRedemptionRecord
{
    public DateOnly MetricDate { get; set; }
    public Guid StoreId { get; set; }
    public string CouponCode { get; set; } = string.Empty;
    public string CurrencyCode { get; set; } = string.Empty;
    public int RedemptionCount { get; set; }
    public long TotalDiscountMinorUnits { get; set; }
    public DateTimeOffset LastProjectedAt { get; set; }
}

internal sealed class DailyReviewSummaryRecord
{
    public DateOnly MetricDate { get; set; }
    public Guid StoreId { get; set; }
    public int PublishedCount { get; set; }
    public int RatingSum { get; set; }
    public DateTimeOffset LastProjectedAt { get; set; }
}

internal sealed class DailyAdCampaignMetricsRecord
{
    public DateOnly MetricDate { get; set; }
    public Guid StoreId { get; set; }
    public Guid CampaignId { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public int ChargedClickCount { get; set; }
    public int InvalidClickCount { get; set; }
    public long SpendMinorUnits { get; set; }
    public long AttributedRevenueMinorUnits { get; set; }
    public int ActivationCount { get; set; }
    public int PauseCount { get; set; }
    public int BudgetExhaustedCount { get; set; }
    public string? LastStatus { get; set; }
    public string? LastPauseReason { get; set; }
    public string? LastInvalidReason { get; set; }
    public DateTimeOffset LastProjectedAt { get; set; }
}

internal sealed class DailyAdPlacementExpiryRecord
{
    public DateOnly MetricDate { get; set; }
    public Guid StoreId { get; set; }
    public int ExpiredCount { get; set; }
    public DateTimeOffset LastProjectedAt { get; set; }
}

internal sealed class DailyVendorSalesRecordConfiguration : IEntityTypeConfiguration<DailyVendorSalesRecord>
{
    public void Configure(EntityTypeBuilder<DailyVendorSalesRecord> builder)
    {
        builder.ToTable("daily_vendor_sales", ReportingDbContext.SchemaName);
        builder.HasKey(x => new { x.SaleDate, x.VendorId, x.CurrencyCode });

        builder.Property(x => x.SaleDate).HasColumnName("sale_date").HasColumnType("date");
        builder.Property(x => x.VendorId).HasColumnName("vendor_id");
        builder.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasMaxLength(3).IsRequired();
        builder.Property(x => x.CompletedOrderCount).HasColumnName("completed_order_count").HasDefaultValue(0);
        builder.Property(x => x.CancelledOrderCount).HasColumnName("cancelled_order_count").HasDefaultValue(0);
        builder.Property(x => x.GrossSalesMinorUnits).HasColumnName("gross_sales_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.CancelledMinorUnits).HasColumnName("cancelled_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.CommissionMinorUnits).HasColumnName("commission_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.EscrowReleasedMinorUnits).HasColumnName("escrow_released_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.LastProjectedAt).HasColumnName("last_projected_at").HasColumnType("timestamp with time zone");

        builder.HasIndex(x => new { x.VendorId, x.SaleDate })
            .HasDatabaseName("ix_daily_vendor_sales_vendor_date");
    }
}

internal sealed class DailyFunnelRecordConfiguration : IEntityTypeConfiguration<DailyFunnelRecord>
{
    public void Configure(EntityTypeBuilder<DailyFunnelRecord> builder)
    {
        builder.ToTable("daily_funnel", ReportingDbContext.SchemaName);
        builder.HasKey(x => x.MetricDate);

        builder.Property(x => x.MetricDate).HasColumnName("metric_date").HasColumnType("date");
        builder.Property(x => x.CheckoutsStarted).HasColumnName("checkouts_started").HasDefaultValue(0);
        builder.Property(x => x.OrderGroupsPlaced).HasColumnName("order_groups_placed").HasDefaultValue(0);
        builder.Property(x => x.PaymentsCaptured).HasColumnName("payments_captured").HasDefaultValue(0);
        builder.Property(x => x.OrdersCompleted).HasColumnName("orders_completed").HasDefaultValue(0);
        builder.Property(x => x.OrdersCancelled).HasColumnName("orders_cancelled").HasDefaultValue(0);
        builder.Property(x => x.LastProjectedAt).HasColumnName("last_projected_at").HasColumnType("timestamp with time zone");
    }
}

internal sealed class DailyGmvRecordConfiguration : IEntityTypeConfiguration<DailyGmvRecord>
{
    public void Configure(EntityTypeBuilder<DailyGmvRecord> builder)
    {
        builder.ToTable("daily_gmv", ReportingDbContext.SchemaName);
        builder.HasKey(x => new { x.MetricDate, x.CurrencyCode });

        builder.Property(x => x.MetricDate).HasColumnName("metric_date").HasColumnType("date");
        builder.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasMaxLength(3).IsRequired();
        builder.Property(x => x.OrderGroupCount).HasColumnName("order_group_count").HasDefaultValue(0);
        builder.Property(x => x.PlacedGmvMinorUnits).HasColumnName("placed_gmv_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.CapturedGmvMinorUnits).HasColumnName("captured_gmv_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.RefundedMinorUnits).HasColumnName("refunded_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.LastProjectedAt).HasColumnName("last_projected_at").HasColumnType("timestamp with time zone");
    }
}

internal sealed class DailyTakeRateRecordConfiguration : IEntityTypeConfiguration<DailyTakeRateRecord>
{
    public void Configure(EntityTypeBuilder<DailyTakeRateRecord> builder)
    {
        builder.ToTable("daily_take_rate", ReportingDbContext.SchemaName);
        builder.HasKey(x => new { x.MetricDate, x.CurrencyCode });

        builder.Property(x => x.MetricDate).HasColumnName("metric_date").HasColumnType("date");
        builder.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasMaxLength(3).IsRequired();
        builder.Property(x => x.CapturedGmvMinorUnits).HasColumnName("captured_gmv_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.RefundedMinorUnits).HasColumnName("refunded_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.CommissionMinorUnits).HasColumnName("commission_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.EscrowReleasedMinorUnits).HasColumnName("escrow_released_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.LastProjectedAt).HasColumnName("last_projected_at").HasColumnType("timestamp with time zone");
    }
}

internal sealed class DailyPromoRedemptionRecordConfiguration : IEntityTypeConfiguration<DailyPromoRedemptionRecord>
{
    public void Configure(EntityTypeBuilder<DailyPromoRedemptionRecord> builder)
    {
        builder.ToTable("daily_promo_redemptions", ReportingDbContext.SchemaName);
        builder.HasKey(x => new { x.MetricDate, x.StoreId, x.CouponCode, x.CurrencyCode });

        builder.Property(x => x.MetricDate).HasColumnName("metric_date").HasColumnType("date");
        builder.Property(x => x.StoreId).HasColumnName("store_id");
        builder.Property(x => x.CouponCode).HasColumnName("coupon_code").HasMaxLength(64).IsRequired();
        builder.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasMaxLength(3).IsRequired();
        builder.Property(x => x.RedemptionCount).HasColumnName("redemption_count").HasDefaultValue(0);
        builder.Property(x => x.TotalDiscountMinorUnits).HasColumnName("total_discount_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.LastProjectedAt).HasColumnName("last_projected_at").HasColumnType("timestamp with time zone");
    }
}

internal sealed class DailyReviewSummaryRecordConfiguration : IEntityTypeConfiguration<DailyReviewSummaryRecord>
{
    public void Configure(EntityTypeBuilder<DailyReviewSummaryRecord> builder)
    {
        builder.ToTable("daily_review_summaries", ReportingDbContext.SchemaName);
        builder.HasKey(x => new { x.MetricDate, x.StoreId });

        builder.Property(x => x.MetricDate).HasColumnName("metric_date").HasColumnType("date");
        builder.Property(x => x.StoreId).HasColumnName("store_id");
        builder.Property(x => x.PublishedCount).HasColumnName("published_count").HasDefaultValue(0);
        builder.Property(x => x.RatingSum).HasColumnName("rating_sum").HasDefaultValue(0);
        builder.Property(x => x.LastProjectedAt).HasColumnName("last_projected_at").HasColumnType("timestamp with time zone");
    }
}

internal sealed class DailyAdCampaignMetricsRecordConfiguration : IEntityTypeConfiguration<DailyAdCampaignMetricsRecord>
{
    public void Configure(EntityTypeBuilder<DailyAdCampaignMetricsRecord> builder)
    {
        builder.ToTable("daily_ad_campaign_metrics", ReportingDbContext.SchemaName);
        builder.HasKey(x => new { x.MetricDate, x.StoreId, x.CampaignId });

        builder.Property(x => x.MetricDate).HasColumnName("metric_date").HasColumnType("date");
        builder.Property(x => x.StoreId).HasColumnName("store_id");
        builder.Property(x => x.CampaignId).HasColumnName("campaign_id");
        builder.Property(x => x.CurrencyCode).HasColumnName("currency_code").HasMaxLength(3).IsRequired().HasDefaultValue(string.Empty);
        builder.Property(x => x.ChargedClickCount).HasColumnName("charged_click_count").HasDefaultValue(0);
        builder.Property(x => x.InvalidClickCount).HasColumnName("invalid_click_count").HasDefaultValue(0);
        builder.Property(x => x.SpendMinorUnits).HasColumnName("spend_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.AttributedRevenueMinorUnits).HasColumnName("attributed_revenue_minor_units").HasDefaultValue(0L);
        builder.Property(x => x.ActivationCount).HasColumnName("activation_count").HasDefaultValue(0);
        builder.Property(x => x.PauseCount).HasColumnName("pause_count").HasDefaultValue(0);
        builder.Property(x => x.BudgetExhaustedCount).HasColumnName("budget_exhausted_count").HasDefaultValue(0);
        builder.Property(x => x.LastStatus).HasColumnName("last_status").HasMaxLength(32);
        builder.Property(x => x.LastPauseReason).HasColumnName("last_pause_reason").HasMaxLength(256);
        builder.Property(x => x.LastInvalidReason).HasColumnName("last_invalid_reason").HasMaxLength(256);
        builder.Property(x => x.LastProjectedAt).HasColumnName("last_projected_at").HasColumnType("timestamp with time zone");
    }
}

internal sealed class DailyAdPlacementExpiryRecordConfiguration : IEntityTypeConfiguration<DailyAdPlacementExpiryRecord>
{
    public void Configure(EntityTypeBuilder<DailyAdPlacementExpiryRecord> builder)
    {
        builder.ToTable("daily_ad_placement_expiries", ReportingDbContext.SchemaName);
        builder.HasKey(x => new { x.MetricDate, x.StoreId });

        builder.Property(x => x.MetricDate).HasColumnName("metric_date").HasColumnType("date");
        builder.Property(x => x.StoreId).HasColumnName("store_id");
        builder.Property(x => x.ExpiredCount).HasColumnName("expired_count").HasDefaultValue(0);
        builder.Property(x => x.LastProjectedAt).HasColumnName("last_projected_at").HasColumnType("timestamp with time zone");
    }
}
