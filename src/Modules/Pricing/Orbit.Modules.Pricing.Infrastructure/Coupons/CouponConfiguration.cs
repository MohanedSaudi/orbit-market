using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Coupons;

namespace Orbit.Modules.Pricing.Infrastructure.Coupons;

internal sealed class CouponConfiguration : IEntityTypeConfiguration<Coupon>
{
    public void Configure(EntityTypeBuilder<Coupon> builder)
    {
        builder.ToTable("coupons", table =>
        {
            table.HasCheckConstraint("ck_coupons_used_count_non_negative", "used_count >= 0");
            table.HasCheckConstraint("ck_coupons_global_cap_valid", "global_cap IS NULL OR (global_cap > 0 AND used_count <= global_cap)");
            table.HasCheckConstraint("ck_coupons_per_user_limit_positive", "per_user_limit > 0");
            table.HasCheckConstraint("ck_coupons_window_valid", "ends_at > starts_at");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => CouponId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.Code)
            .HasColumnName("code")
            .HasMaxLength(Coupon.MaxCodeLength)
            .IsRequired();

        builder.Property(x => x.DiscountKind)
            .HasColumnName("discount_kind")
            .HasConversion<string>()
            .HasMaxLength(24)
            .IsRequired();

        builder.Property(x => x.Percentage)
            .HasColumnName("percentage")
            .HasPrecision(5, 2)
            .IsRequired();

        builder.OwnsOne(x => x.FixedAmount, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("fixed_amount_minor_units");
            money.Property(m => m.Currency)
                .HasColumnName("fixed_amount_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value);
        });

        builder.OwnsOne(x => x.MaxDiscount, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("max_discount_minor_units");
            money.Property(m => m.Currency)
                .HasColumnName("max_discount_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value);
        });

        builder.OwnsOne(x => x.MinimumBasket, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("minimum_basket_minor_units");
            money.Property(m => m.Currency)
                .HasColumnName("minimum_basket_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value);
        });

        builder.ComplexProperty(x => x.Cap, cap =>
        {
            cap.Property(c => c.GlobalCap).HasColumnName("global_cap");
            cap.Property(c => c.PerUserLimit).HasColumnName("per_user_limit").IsRequired();
        });

        builder.OwnsOne(x => x.EffectiveWindow, window =>
        {
            window.Property(w => w.Start).HasColumnName("starts_at").IsRequired();
            window.Property(w => w.End).HasColumnName("ends_at").IsRequired();
        });
        builder.Navigation(x => x.EffectiveWindow).IsRequired();

        builder.Property(x => x.UsedCount)
            .HasColumnName("used_count")
            .IsRequired();

        builder.Property(x => x.IsActive)
            .HasColumnName("is_active")
            .IsRequired();

        builder.Property(x => x.IsStackable)
            .HasColumnName("is_stackable")
            .IsRequired();

        builder.Property(x => x.AllowFlashSaleItems)
            .HasColumnName("allow_flash_sale_items")
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => new { x.StoreId, x.Code })
            .IsUnique()
            .HasDatabaseName("ux_coupons_store_code");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_coupons_created_at_id");
    }
}

internal sealed class CouponUserUsageConfiguration : IEntityTypeConfiguration<CouponUserUsage>
{
    public void Configure(EntityTypeBuilder<CouponUserUsage> builder)
    {
        builder.ToTable("coupon_user_usages", table =>
        {
            table.HasCheckConstraint("ck_coupon_user_usages_used_count_non_negative", "used_count >= 0");
        });

        // Composite PK guarantees unique (coupon_id, buyer_id) for per-user cap atomicity.
        builder.HasKey(x => new { x.CouponId, x.BuyerId });

        builder.Property(x => x.CouponId)
            .HasColumnName("coupon_id")
            .HasConversion(id => id.Value, value => CouponId.From(value))
            .IsRequired();

        builder.Property(x => x.BuyerId)
            .HasColumnName("buyer_id")
            .IsRequired();

        builder.Property(x => x.UsedCount)
            .HasColumnName("used_count")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasOne<Coupon>()
            .WithMany()
            .HasForeignKey(x => x.CouponId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CouponRedemptionConfiguration : IEntityTypeConfiguration<CouponRedemption>
{
    public void Configure(EntityTypeBuilder<CouponRedemption> builder)
    {
        builder.ToTable("coupon_redemptions", table =>
        {
            table.HasCheckConstraint("ck_coupon_redemptions_discount_non_negative", "discount_minor_units >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => CouponRedemptionId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.CouponId)
            .HasColumnName("coupon_id")
            .HasConversion(id => id.Value, value => CouponId.From(value))
            .IsRequired();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.CouponCode)
            .HasColumnName("coupon_code")
            .HasMaxLength(Coupon.MaxCodeLength)
            .IsRequired();

        builder.Property(x => x.BuyerId)
            .HasColumnName("buyer_id")
            .IsRequired();

        builder.Property(x => x.OrderGroupId)
            .HasColumnName("order_group_id")
            .IsRequired();

        builder.ComplexProperty(x => x.DiscountAmount, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("discount_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("discount_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(x => x.RedeemedAt)
            .HasColumnName("redeemed_at")
            .IsRequired();

        builder.Property(x => x.RevertedAt)
            .HasColumnName("reverted_at");

        builder.Property(x => x.RevertReason)
            .HasColumnName("revert_reason")
            .HasMaxLength(256);

        builder.HasOne<Coupon>()
            .WithMany()
            .HasForeignKey(x => x.CouponId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.CouponId, x.OrderGroupId })
            .IsUnique()
            .HasDatabaseName("ux_coupon_redemptions_coupon_order_group");

        builder.HasIndex(x => new { x.OrderGroupId, x.Status })
            .HasDatabaseName("ix_coupon_redemptions_order_group_status");

        builder.HasIndex(x => new { x.CouponId, x.BuyerId })
            .HasDatabaseName("ix_coupon_redemptions_coupon_buyer");
    }
}
