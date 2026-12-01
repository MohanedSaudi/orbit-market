using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Infrastructure.Persistence;

internal sealed class StockItemConfiguration : IEntityTypeConfiguration<StockItem>
{
    public void Configure(EntityTypeBuilder<StockItem> builder)
    {
        builder.ToTable("stock_items", table =>
        {
            table.HasCheckConstraint("ck_stock_items_on_hand_non_negative", "on_hand >= 0");
            table.HasCheckConstraint("ck_stock_items_reserved_non_negative", "reserved >= 0");
            table.HasCheckConstraint("ck_stock_items_available_non_negative", "on_hand >= reserved");
            table.HasCheckConstraint("ck_stock_items_low_stock_threshold_non_negative", "low_stock_threshold >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => StockItemId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.SkuId)
            .HasColumnName("sku_id")
            .HasConversion(id => id.Value, value => SkuId.From(value))
            .IsRequired();

        builder.Property(x => x.WarehouseId)
            .HasColumnName("warehouse_id")
            .HasConversion(id => id.Value, value => WarehouseId.From(value))
            .IsRequired();

        builder.Property(x => x.SkuCode)
            .HasColumnName("sku_code")
            .HasMaxLength(StockItem.MaxSkuCodeLength)
            .IsRequired();

        builder.Property(x => x.OnHand)
            .HasColumnName("on_hand")
            .HasConversion(q => q.Value, value => Quantity.Create(value).Value)
            .IsRequired();

        builder.Property(x => x.Reserved)
            .HasColumnName("reserved")
            .HasConversion(q => q.Value, value => Quantity.Create(value).Value)
            .IsRequired();

        builder.Ignore(x => x.Available);

        builder.Property(x => x.LowStockThreshold)
            .HasColumnName("low_stock_threshold")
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

        builder.Ignore(x => x.Adjustments);

        builder.HasMany<StockAdjustment>("_adjustments")
            .WithOne()
            .HasForeignKey(a => a.StockItemId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation("_adjustments")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => new { x.SkuId, x.WarehouseId })
            .IsUnique()
            .HasDatabaseName("ux_stock_items_sku_id_warehouse_id");

        builder.HasIndex(x => new { x.StoreId, x.SkuId })
            .HasDatabaseName("ix_stock_items_store_id_sku_id");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_stock_items_created_at_id");
    }
}

internal sealed class StockAdjustmentConfiguration : IEntityTypeConfiguration<StockAdjustment>
{
    public void Configure(EntityTypeBuilder<StockAdjustment> builder)
    {
        builder.ToTable("stock_adjustments");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => StockAdjustmentId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.StockItemId)
            .HasColumnName("stock_item_id")
            .HasConversion(id => id.Value, value => StockItemId.From(value))
            .IsRequired();

        builder.Property(x => x.Delta)
            .HasColumnName("delta")
            .IsRequired();

        builder.Property(x => x.OnHandBefore)
            .HasColumnName("on_hand_before")
            .IsRequired();

        builder.Property(x => x.OnHandAfter)
            .HasColumnName("on_hand_after")
            .IsRequired();

        builder.Property(x => x.Reason)
            .HasColumnName("reason")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.Reference)
            .HasColumnName("reference")
            .HasMaxLength(StockAdjustment.MaxReferenceLength);

        builder.Property(x => x.ActorUserId)
            .HasColumnName("actor_user_id");

        builder.Property(x => x.OccurredAt)
            .HasColumnName("occurred_at")
            .IsRequired();

        builder.HasIndex(x => new { x.StockItemId, x.OccurredAt })
            .HasDatabaseName("ix_stock_adjustments_stock_item_id_occurred_at");
    }
}
