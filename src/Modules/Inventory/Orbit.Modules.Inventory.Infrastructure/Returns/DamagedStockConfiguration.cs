using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.Returns;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Infrastructure.Returns;

internal sealed class InspectionResultConfiguration : IEntityTypeConfiguration<InspectionResult>
{
    public void Configure(EntityTypeBuilder<InspectionResult> builder)
    {
        builder.ToTable("return_inspections", table =>
        {
            table.HasCheckConstraint("ck_return_inspections_quantity_positive", "quantity IS NULL OR quantity > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => InspectionResultId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.ShipmentId)
            .HasColumnName("shipment_id")
            .IsRequired();

        builder.Property(x => x.SubOrderId)
            .HasColumnName("sub_order_id")
            .IsRequired();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.StockItemId)
            .HasColumnName("stock_item_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? StockItemId.From(value.Value) : null);

        builder.Property(x => x.SkuId)
            .HasColumnName("sku_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? SkuId.From(value.Value) : null);

        builder.Property(x => x.Quantity)
            .HasColumnName("quantity")
            .HasConversion(
                q => q == null ? (int?)null : q.Value,
                value => value.HasValue ? Quantity.Create(value.Value).Value : null);

        builder.Property(x => x.Condition)
            .HasColumnName("condition")
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(x => x.Notes)
            .HasColumnName("notes")
            .HasMaxLength(InspectionResult.MaxNotesLength);

        builder.Property(x => x.InspectedByUserId)
            .HasColumnName("inspected_by_user_id");

        builder.Property(x => x.ReceivedAt)
            .HasColumnName("received_at")
            .IsRequired();

        builder.Property(x => x.InspectedAt)
            .HasColumnName("inspected_at");

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => x.ShipmentId)
            .IsUnique()
            .HasDatabaseName("ux_return_inspections_shipment_id");

        builder.HasIndex(x => x.SubOrderId)
            .IsUnique()
            .HasDatabaseName("ux_return_inspections_sub_order_id");

        builder.HasIndex(x => new { x.StoreId, x.CreatedAt })
            .HasDatabaseName("ix_return_inspections_store_id_created_at");
    }
}

internal sealed class DamagedStockConfiguration : IEntityTypeConfiguration<DamagedStockEntry>
{
    public void Configure(EntityTypeBuilder<DamagedStockEntry> builder)
    {
        builder.ToTable("damaged_stock", table =>
        {
            table.HasCheckConstraint("ck_damaged_stock_quantity_positive", "quantity > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => DamagedStockEntryId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.InspectionResultId)
            .HasColumnName("inspection_result_id")
            .HasConversion(id => id.Value, value => InspectionResultId.From(value))
            .IsRequired();

        builder.Property(x => x.StockItemId)
            .HasColumnName("stock_item_id")
            .HasConversion(id => id.Value, value => StockItemId.From(value))
            .IsRequired();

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

        builder.Property(x => x.SubOrderId)
            .HasColumnName("sub_order_id")
            .IsRequired();

        builder.Property(x => x.ShipmentId)
            .HasColumnName("shipment_id")
            .IsRequired();

        builder.Property(x => x.Quantity)
            .HasColumnName("quantity")
            .HasConversion(q => q.Value, value => Quantity.Create(value).Value)
            .IsRequired();

        builder.Property(x => x.Notes)
            .HasColumnName("notes")
            .HasMaxLength(InspectionResult.MaxNotesLength);

        builder.Property(x => x.RecordedByUserId)
            .HasColumnName("recorded_by_user_id")
            .IsRequired();

        builder.Property(x => x.RecordedAt)
            .HasColumnName("recorded_at")
            .IsRequired();

        builder.HasIndex(x => x.InspectionResultId)
            .IsUnique()
            .HasDatabaseName("ux_damaged_stock_inspection_result_id");

        builder.HasIndex(x => new { x.StoreId, x.RecordedAt })
            .HasDatabaseName("ix_damaged_stock_store_id_recorded_at");
    }
}
