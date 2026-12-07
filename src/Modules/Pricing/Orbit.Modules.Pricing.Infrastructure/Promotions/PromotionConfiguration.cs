using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.Discounts;
using Orbit.Modules.Pricing.Domain.Promotions;

namespace Orbit.Modules.Pricing.Infrastructure.Promotions;

internal sealed class PromotionConfiguration : IEntityTypeConfiguration<Promotion>
{
    private static readonly ValueConverter<IReadOnlyList<Guid>, string> GuidListConverter = new(
        v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
        v => string.IsNullOrWhiteSpace(v)
            ? Array.Empty<Guid>()
            : JsonSerializer.Deserialize<Guid[]>(v, (JsonSerializerOptions?)null) ?? Array.Empty<Guid>());

    private static readonly ValueComparer<IReadOnlyList<Guid>> GuidListComparer = new(
        (left, right) => left != null && right != null && left.SequenceEqual(right),
        list => list.Aggregate(0, static (acc, item) => HashCode.Combine(acc, item)),
        list => list.ToArray());

    public void Configure(EntityTypeBuilder<Promotion> builder)
    {
        builder.ToTable("promotions", table =>
        {
            table.HasCheckConstraint("ck_promotions_spent_non_negative", "spent_budget_minor_units >= 0");
            table.HasCheckConstraint(
                "ck_promotions_total_budget_valid",
                "total_budget_minor_units IS NULL OR (total_budget_minor_units > 0 AND spent_budget_minor_units <= total_budget_minor_units)");
            table.HasCheckConstraint("ck_promotions_window_valid", "ends_at > starts_at");
            table.HasCheckConstraint("ck_promotions_vendor_funding", "rule_funding = 'Vendor'");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => PromotionId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.CampaignId)
            .HasColumnName("campaign_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? PlatformCampaignId.From(value.Value) : null);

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

        builder.OwnsOne(x => x.Rule, rule =>
        {
            rule.Property(r => r.DiscountKind)
                .HasColumnName("rule_discount_kind")
                .HasConversion<string>()
                .HasMaxLength(24)
                .IsRequired();

            rule.Property(r => r.Percentage)
                .HasColumnName("rule_percentage")
                .HasPrecision(5, 2)
                .IsRequired();

            rule.Property(r => r.AmountMinorUnits)
                .HasColumnName("rule_amount_minor_units");

            rule.Property(r => r.MaxDiscountMinorUnits)
                .HasColumnName("rule_max_discount_minor_units");

            rule.Property(r => r.MinimumBasketMinorUnits)
                .HasColumnName("rule_minimum_basket_minor_units");

            rule.Property(r => r.BuyQuantity)
                .HasColumnName("rule_buy_quantity");

            rule.Property(r => r.GetQuantity)
                .HasColumnName("rule_get_quantity");

            rule.Property(r => r.Currency)
                .HasColumnName("rule_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();

            rule.Property(r => r.Funding)
                .HasColumnName("rule_funding")
                .HasConversion<string>()
                .HasMaxLength(16)
                .IsRequired();

            rule.Property(r => r.TargetSkuIds)
                .HasColumnName("rule_target_sku_ids")
                .HasColumnType("jsonb")
                .HasConversion(GuidListConverter, GuidListComparer)
                .IsRequired();
        });
        builder.Navigation(x => x.Rule).IsRequired();

        builder.Property(x => x.AllowsCouponStacking)
            .HasColumnName("allows_coupon_stacking")
            .IsRequired();

        builder.Property(x => x.IsActive)
            .HasColumnName("is_active")
            .IsRequired();

        builder.Property(x => x.ExpiredAt)
            .HasColumnName("expired_at");

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasOne<PlatformCampaign>()
            .WithMany()
            .HasForeignKey(x => x.CampaignId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.StoreId, x.IsActive })
            .HasDatabaseName("ix_promotions_store_active");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_promotions_created_at_id");

        builder.HasIndex(x => new { x.CampaignId, x.StoreId })
            .IsUnique()
            .HasFilter("campaign_id IS NOT NULL")
            .HasDatabaseName("ux_promotions_campaign_store");
    }
}

internal sealed class PlatformCampaignConfiguration : IEntityTypeConfiguration<PlatformCampaign>
{
    public void Configure(EntityTypeBuilder<PlatformCampaign> builder)
    {
        builder.ToTable("platform_campaigns", table =>
        {
            table.HasCheckConstraint("ck_platform_campaigns_window_valid", "ends_at > starts_at");
            table.HasCheckConstraint("ck_platform_campaigns_vendor_funding", "funding = 'Vendor'");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => PlatformCampaignId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.Name)
            .HasColumnName("name")
            .HasMaxLength(PlatformCampaign.MaxNameLength)
            .IsRequired();

        builder.Property(x => x.Description)
            .HasColumnName("description")
            .HasMaxLength(PlatformCampaign.MaxDescriptionLength);

        builder.OwnsOne(x => x.EffectiveWindow, window =>
        {
            window.Property(w => w.Start).HasColumnName("starts_at").IsRequired();
            window.Property(w => w.End).HasColumnName("ends_at").IsRequired();
        });
        builder.Navigation(x => x.EffectiveWindow).IsRequired();

        builder.Property(x => x.Funding)
            .HasColumnName("funding")
            .HasConversion<string>()
            .HasMaxLength(16)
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

        builder.HasIndex(x => new { x.IsActive, x.CreatedAt })
            .HasDatabaseName("ix_platform_campaigns_active_created_at");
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
