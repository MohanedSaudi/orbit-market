using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Placements;

namespace Orbit.Modules.Ads.Infrastructure.Persistence;

internal sealed class PlacementSlotConfiguration : IEntityTypeConfiguration<PlacementSlot>
{
    public void Configure(EntityTypeBuilder<PlacementSlot> builder)
    {
        builder.ToTable("placement_slots", table =>
        {
            table.HasCheckConstraint("ck_placement_slots_daily_rate_positive", "daily_rate_minor_units > 0");
            table.HasCheckConstraint("ck_placement_slots_duration_valid", "min_duration_days >= 1 AND max_duration_days >= min_duration_days");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => PlacementSlotId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.Code)
            .HasColumnName("code")
            .HasMaxLength(PlacementSlot.MaxCodeLength)
            .IsRequired();

        builder.Property(x => x.NameEn)
            .HasColumnName("name_en")
            .HasMaxLength(PlacementSlot.MaxNameLength)
            .IsRequired();

        builder.Property(x => x.NameAr)
            .HasColumnName("name_ar")
            .HasMaxLength(PlacementSlot.MaxNameLength)
            .IsRequired();

        builder.ComplexProperty(x => x.DailyRate, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("daily_rate_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("daily_rate_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.MinDurationDays)
            .HasColumnName("min_duration_days")
            .IsRequired();

        builder.Property(x => x.MaxDurationDays)
            .HasColumnName("max_duration_days")
            .IsRequired();

        builder.Property(x => x.IsActive)
            .HasColumnName("is_active")
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => x.Code)
            .IsUnique()
            .HasDatabaseName("ux_placement_slots_code");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_placement_slots_created_at_id");
    }
}

internal sealed class PlacementBookingConfiguration : IEntityTypeConfiguration<PlacementBooking>
{
    public void Configure(EntityTypeBuilder<PlacementBooking> builder)
    {
        builder.ToTable("placement_bookings", table =>
        {
            table.HasCheckConstraint("ck_placement_bookings_period_valid", "ends_at > starts_at");
            table.HasCheckConstraint("ck_placement_bookings_total_fee_positive", "total_fee_minor_units > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => PlacementBookingId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.SlotId)
            .HasColumnName("slot_id")
            .HasConversion(id => id.Value, value => PlacementSlotId.From(value))
            .IsRequired();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.OwnsOne(x => x.Period, period =>
        {
            period.Property(p => p.Start).HasColumnName("starts_at").IsRequired();
            period.Property(p => p.End).HasColumnName("ends_at").IsRequired();
        });
        builder.Navigation(x => x.Period).IsRequired();

        builder.ComplexProperty(x => x.TotalFee, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("total_fee_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("total_fee_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.CreativeUrl)
            .HasColumnName("creative_url")
            .HasMaxLength(PlacementBooking.MaxCreativeUrlLength);

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.Property(x => x.CancelledAt)
            .HasColumnName("cancelled_at");

        builder.Property(x => x.ExpiredAt)
            .HasColumnName("expired_at");

        builder.HasOne<PlacementSlot>()
            .WithMany()
            .HasForeignKey(x => x.SlotId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.SlotId)
            .HasDatabaseName("ix_placement_bookings_slot_id");

        builder.HasIndex(x => new { x.StoreId, x.Status })
            .HasDatabaseName("ix_placement_bookings_store_status");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_placement_bookings_created_at_id");
    }
}
