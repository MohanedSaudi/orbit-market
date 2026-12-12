using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Domain.FlashSales;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Infrastructure.FlashSales;

internal sealed class FlashSaleBuyerUsageRecord
{
    public FlashSaleRuleId FlashSaleRuleId { get; init; } = null!;

    public Guid BuyerId { get; init; }

    public int ReservedQuantity { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

internal sealed class FlashSaleRuleConfiguration : IEntityTypeConfiguration<FlashSaleRule>
{
    public void Configure(EntityTypeBuilder<FlashSaleRule> builder)
    {
        builder.ToTable("flash_sale_rules", table =>
        {
            table.HasCheckConstraint("ck_flash_sale_rules_max_per_buyer_positive", "max_per_buyer >= 1");
            table.HasCheckConstraint("ck_flash_sale_rules_total_allocated_positive", "total_allocated >= 1");
            table.HasCheckConstraint("ck_flash_sale_rules_bucket_count_range", "bucket_count >= 1 AND bucket_count <= 64");
            table.HasCheckConstraint("ck_flash_sale_rules_valid_window", "ends_at > starts_at");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => FlashSaleRuleId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.StockItemId)
            .HasColumnName("stock_item_id")
            .HasConversion(id => id.Value, value => StockItemId.From(value))
            .IsRequired();

        builder.Property(x => x.SkuId)
            .HasColumnName("sku_id")
            .HasConversion(id => id.Value, value => SkuId.From(value))
            .IsRequired();

        builder.Property(x => x.PurchaseLimit)
            .HasColumnName("max_per_buyer")
            .HasConversion(limit => limit.MaxPerBuyer, value => PurchaseLimit.Create(value).Value)
            .IsRequired();

        builder.Property(x => x.TotalAllocated)
            .HasColumnName("total_allocated")
            .HasConversion(q => q.Value, value => Quantity.CreatePositive(value).Value)
            .IsRequired();

        builder.Property(x => x.BucketCount)
            .HasColumnName("bucket_count")
            .IsRequired();

        builder.Property(x => x.StartsAt)
            .HasColumnName("starts_at")
            .IsRequired();

        builder.Property(x => x.EndsAt)
            .HasColumnName("ends_at")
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

        builder.Ignore(x => x.Buckets);

        builder.HasOne<StockItem>()
            .WithMany()
            .HasForeignKey(x => x.StockItemId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany<FlashSaleBucket>("_buckets")
            .WithOne()
            .HasForeignKey(b => b.FlashSaleRuleId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation("_buckets")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => new { x.SkuId, x.StartsAt, x.EndsAt })
            .HasFilter("is_active = TRUE")
            .HasDatabaseName("ix_flash_sale_rules_sku_id_active_window");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_flash_sale_rules_created_at_id");
    }
}

internal sealed class FlashSaleBucketConfiguration : IEntityTypeConfiguration<FlashSaleBucket>
{
    public void Configure(EntityTypeBuilder<FlashSaleBucket> builder)
    {
        builder.ToTable("flash_sale_buckets", table =>
        {
            table.HasCheckConstraint("ck_flash_sale_buckets_index_non_negative", "bucket_index >= 0");
            table.HasCheckConstraint("ck_flash_sale_buckets_allocated_non_negative", "allocated >= 0");
            table.HasCheckConstraint("ck_flash_sale_buckets_reserved_non_negative", "reserved >= 0");
            table.HasCheckConstraint("ck_flash_sale_buckets_committed_non_negative", "committed >= 0");
            table.HasCheckConstraint("ck_flash_sale_buckets_capacity", "reserved + committed <= allocated");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => FlashSaleBucketId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.FlashSaleRuleId)
            .HasColumnName("flash_sale_rule_id")
            .HasConversion(id => id.Value, value => FlashSaleRuleId.From(value))
            .IsRequired();

        builder.Property(x => x.SkuId)
            .HasColumnName("sku_id")
            .HasConversion(id => id.Value, value => SkuId.From(value))
            .IsRequired();

        builder.Property(x => x.BucketIndex)
            .HasColumnName("bucket_index")
            .IsRequired();

        builder.Property(x => x.Allocated)
            .HasColumnName("allocated")
            .HasConversion(q => q.Value, value => Quantity.Create(value).Value)
            .IsRequired();

        builder.Property(x => x.Reserved)
            .HasColumnName("reserved")
            .HasConversion(q => q.Value, value => Quantity.Create(value).Value)
            .IsRequired();

        builder.Property(x => x.Committed)
            .HasColumnName("committed")
            .HasConversion(q => q.Value, value => Quantity.Create(value).Value)
            .IsRequired();

        builder.Ignore(x => x.Available);

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => new { x.FlashSaleRuleId, x.BucketIndex })
            .IsUnique()
            .HasDatabaseName("ux_flash_sale_buckets_rule_id_bucket_index");
    }
}

internal sealed class FlashSaleBuyerUsageConfiguration : IEntityTypeConfiguration<FlashSaleBuyerUsageRecord>
{
    public void Configure(EntityTypeBuilder<FlashSaleBuyerUsageRecord> builder)
    {
        builder.ToTable("flash_sale_buyer_usages", table =>
        {
            table.HasCheckConstraint("ck_flash_sale_buyer_usages_reserved_non_negative", "reserved_quantity >= 0");
        });

        builder.HasKey(x => new { x.FlashSaleRuleId, x.BuyerId });

        builder.Property(x => x.FlashSaleRuleId)
            .HasColumnName("flash_sale_rule_id")
            .HasConversion(id => id.Value, value => FlashSaleRuleId.From(value))
            .IsRequired();

        builder.Property(x => x.BuyerId)
            .HasColumnName("buyer_id")
            .IsRequired();

        builder.Property(x => x.ReservedQuantity)
            .HasColumnName("reserved_quantity")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasOne<FlashSaleRule>()
            .WithMany()
            .HasForeignKey(x => x.FlashSaleRuleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
