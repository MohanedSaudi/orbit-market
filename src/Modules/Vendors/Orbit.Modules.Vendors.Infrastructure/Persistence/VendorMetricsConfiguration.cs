using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Plans;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Domain.Tiers;

namespace Orbit.Modules.Vendors.Infrastructure.Persistence;

internal sealed class VendorMetricsConfiguration : IEntityTypeConfiguration<VendorMetrics>
{
    public void Configure(EntityTypeBuilder<VendorMetrics> builder)
    {
        builder.ToTable("vendor_metrics");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("store_id")
            .HasConversion(id => id.Value, value => StoreId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.CurrentTier)
            .HasColumnName("current_tier")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.PendingDowngradeTier)
            .HasColumnName("pending_downgrade_tier")
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(x => x.GraceWarningIssuedAt).HasColumnName("grace_warning_issued_at");
        builder.Property(x => x.GraceEndsAt).HasColumnName("grace_ends_at");
        builder.Property(x => x.LastEvaluatedAt).HasColumnName("last_evaluated_at");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.Ignore(x => x.IsInDowngradeGrace);

        builder.OwnsOne(x => x.LatestMetrics, snap =>
        {
            snap.Property(s => s.WindowStart).HasColumnName("latest_window_start");
            snap.Property(s => s.WindowEnd).HasColumnName("latest_window_end");
            snap.Property(s => s.WindowDays).HasColumnName("latest_window_days");
            snap.Property(s => s.CompletedOrders).HasColumnName("latest_completed_orders");
            snap.Property(s => s.CancelledOrders).HasColumnName("latest_cancelled_orders");
            snap.Property(s => s.LateShipments).HasColumnName("latest_late_shipments");
            snap.Property(s => s.FaultyReturns).HasColumnName("latest_faulty_returns");
            snap.Property(s => s.AverageRating).HasColumnName("latest_average_rating").HasPrecision(5, 4);
            snap.Ignore(s => s.CancellationRate);
            snap.Ignore(s => s.LateShipmentRate);
            snap.Ignore(s => s.FaultyReturnRate);
        });

        builder.HasIndex(x => x.LastEvaluatedAt).HasDatabaseName("ix_vendor_metrics_last_evaluated_at");
    }
}

internal sealed class PlanSubscriptionConfiguration : IEntityTypeConfiguration<PlanSubscription>
{
    public void Configure(EntityTypeBuilder<PlanSubscription> builder)
    {
        builder.ToTable("plan_subscriptions");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("store_id")
            .HasConversion(id => id.Value, value => StoreId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.Plan)
            .HasColumnName("plan")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.OwnsOne(x => x.MonthlyFee, fee =>
        {
            fee.Property(m => m.MinorUnits).HasColumnName("monthly_fee_minor_units");
            fee.Property(m => m.Currency)
                .HasColumnName("monthly_fee_currency")
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .HasMaxLength(3);
            fee.Ignore(m => m.IsZero);
            fee.Ignore(m => m.Amount);
        });

        builder.Property(x => x.CommissionReductionRate)
            .HasColumnName("commission_reduction_rate")
            .HasPrecision(5, 4)
            .IsRequired();

        builder.Property(x => x.StartedAt).HasColumnName("started_at");
        builder.Property(x => x.CurrentPeriodEndsAt).HasColumnName("current_period_ends_at");
        builder.Property(x => x.CancelledAt).HasColumnName("cancelled_at");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
    }
}

internal sealed class VendorMetricEventConfiguration : IEntityTypeConfiguration<VendorMetricEventRecord>
{
    public void Configure(EntityTypeBuilder<VendorMetricEventRecord> builder)
    {
        builder.ToTable("vendor_metric_events");
        builder.HasKey(x => x.EventId);

        builder.Property(x => x.EventId).HasColumnName("event_id").ValueGeneratedNever();
        builder.Property(x => x.StoreId).HasColumnName("store_id").IsRequired();
        builder.Property(x => x.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.OccurredAt).HasColumnName("occurred_at").IsRequired();
        builder.Property(x => x.SubOrderId).HasColumnName("sub_order_id");
        builder.Property(x => x.Rating).HasColumnName("rating");

        builder.HasIndex(x => new { x.StoreId, x.OccurredAt })
            .HasDatabaseName("ix_vendor_metric_events_store_occurred");
    }
}
