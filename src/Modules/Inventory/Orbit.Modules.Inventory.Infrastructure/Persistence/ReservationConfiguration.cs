using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.FlashSales;
using Orbit.Modules.Inventory.Domain.Reservations;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Infrastructure.Persistence;

internal sealed class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> builder)
    {
        builder.ToTable("reservations");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => ReservationId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.OrderGroupId)
            .HasColumnName("order_group_id")
            .IsRequired();

        builder.Property(x => x.BuyerId)
            .HasColumnName("buyer_id")
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.ExpiresAt)
            .HasColumnName("expires_at")
            .IsRequired();

        builder.Property(x => x.CommittedAt)
            .HasColumnName("committed_at");

        builder.Property(x => x.ReleasedAt)
            .HasColumnName("released_at");

        builder.Property(x => x.ExpiredAt)
            .HasColumnName("expired_at");

        builder.Property(x => x.ReleaseReason)
            .HasColumnName("release_reason")
            .HasMaxLength(Reservation.MaxReleaseReasonLength);

        builder.Ignore(x => x.Lines);

        builder.HasMany<ReservationLine>("_lines")
            .WithOne()
            .HasForeignKey(l => l.ReservationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation("_lines")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.OrderGroupId)
            .IsUnique()
            .HasDatabaseName("ux_reservations_order_group_id");

        builder.HasIndex(x => x.ExpiresAt)
            .HasFilter("status = 'Active'")
            .HasDatabaseName("ix_reservations_active_expires_at");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_reservations_created_at_id");
    }
}

internal sealed class ReservationLineConfiguration : IEntityTypeConfiguration<ReservationLine>
{
    public void Configure(EntityTypeBuilder<ReservationLine> builder)
    {
        builder.ToTable("reservation_lines", table =>
        {
            table.HasCheckConstraint("ck_reservation_lines_quantity_positive", "quantity > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => ReservationLineId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.ReservationId)
            .HasColumnName("reservation_id")
            .HasConversion(id => id.Value, value => ReservationId.From(value))
            .IsRequired();

        builder.Property(x => x.StockItemId)
            .HasColumnName("stock_item_id")
            .HasConversion(id => id.Value, value => StockItemId.From(value))
            .IsRequired();

        builder.Property(x => x.SkuId)
            .HasColumnName("sku_id")
            .HasConversion(id => id.Value, value => SkuId.From(value))
            .IsRequired();

        builder.Property(x => x.Quantity)
            .HasColumnName("quantity")
            .HasConversion(q => q.Value, value => Quantity.CreatePositive(value).Value)
            .IsRequired();

        builder.Property(x => x.FlashSaleRuleId)
            .HasColumnName("flash_sale_rule_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? FlashSaleRuleId.From(value.Value) : null);

        builder.Property(x => x.FlashSaleBucketId)
            .HasColumnName("flash_sale_bucket_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? FlashSaleBucketId.From(value.Value) : null);

        builder.HasIndex(x => new { x.ReservationId, x.SkuId })
            .IsUnique()
            .HasDatabaseName("ux_reservation_lines_reservation_id_sku_id");
    }
}
