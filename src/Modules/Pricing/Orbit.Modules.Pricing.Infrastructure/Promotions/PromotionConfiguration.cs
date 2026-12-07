using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Infrastructure.Promotions;

internal sealed class PromotionConfiguration : IEntityTypeConfiguration<Promotion>
{
    public void Configure(EntityTypeBuilder<Promotion> builder)
    {
        builder.ToTable("promotions", table =>
        {
            table.HasCheckConstraint("ck_promotions_spent_non_negative", "spent_budget_minor_units >= 0");
            table.HasCheckConstraint(
                "ck_promotions_total_budget_valid",
                "total_budget_minor_units IS NULL OR (total_budget_minor_units > 0 AND spent_budget_minor_units <= total_budget_minor_units)");
            table.HasCheckConstraint("ck_promotions_window_valid", "ends_at > starts_at");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => PromotionId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.Name)
            .HasColumnName("name")
            .HasMaxLength(Promotion.MaxNameLength)
            .IsRequired();

        builder.Property(x => x.Stage)
            .HasColumnName("stage")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(x => x.StackingGroup)
            .HasColumnName("stacking_group")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(x => x.Priority)
            .HasColumnName("priority")
            .IsRequired();

        builder.OwnsOne(x => x.EffectiveWindow, window =>
        {
            window.Property(w => w.Start).HasColumnName("starts_at").IsRequired();
            window.Property(w => w.End).HasColumnName("ends_at").IsRequired();
        });
        builder.Navigation(x => x.EffectiveWindow).IsRequired();

        builder.ComplexProperty(x => x.Budget, budget =>
        {
            budget.Property(b => b.TotalBudgetMinorUnits).HasColumnName("total_budget_minor_units");
            budget.Property(b => b.SpentBudgetMinorUnits).HasColumnName("spent_budget_minor_units").IsRequired();
            budget.Property(b => b.Currency)
                .HasColumnName("budget_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.AllowsCouponStacking)
            .HasColumnName("allows_coupon_stacking")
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

        builder.HasIndex(x => new { x.StoreId, x.IsActive })
            .HasDatabaseName("ix_promotions_store_active");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_promotions_created_at_id");
    }
}

internal sealed class PromotionBudgetUsageConfiguration : IEntityTypeConfiguration<PromotionBudgetUsage>
{
    public void Configure(EntityTypeBuilder<PromotionBudgetUsage> builder)
    {
        builder.ToTable("promotion_budget_usages", table =>
        {
            table.HasCheckConstraint("ck_promotion_budget_usages_amount_positive", "amount_minor_units > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => PromotionBudgetUsageId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.PromotionId)
            .HasColumnName("promotion_id")
            .HasConversion(id => id.Value, value => PromotionId.From(value))
            .IsRequired();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.OrderGroupId)
            .HasColumnName("order_group_id")
            .IsRequired();

        builder.Property(x => x.BuyerId)
            .HasColumnName("buyer_id")
            .IsRequired();

        builder.ComplexProperty(x => x.Amount, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("amount_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("amount_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(x => x.ReservedAt)
            .HasColumnName("reserved_at")
            .IsRequired();

        builder.Property(x => x.RevertedAt)
            .HasColumnName("reverted_at");

        builder.Property(x => x.RevertReason)
            .HasColumnName("revert_reason")
            .HasMaxLength(256);

        builder.HasOne<Promotion>()
            .WithMany()
            .HasForeignKey(x => x.PromotionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.PromotionId, x.OrderGroupId })
            .IsUnique()
            .HasDatabaseName("ux_promotion_budget_usages_promotion_order_group");

        builder.HasIndex(x => new { x.OrderGroupId, x.Status })
            .HasDatabaseName("ix_promotion_budget_usages_order_group_status");
    }
}
