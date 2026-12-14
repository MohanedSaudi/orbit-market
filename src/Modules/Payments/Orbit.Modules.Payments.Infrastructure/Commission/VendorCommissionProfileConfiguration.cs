using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Payments.Domain.Commission;

namespace Orbit.Modules.Payments.Infrastructure.Commission;

internal sealed class VendorCommissionProfileConfiguration : IEntityTypeConfiguration<VendorCommissionProfile>
{
    public void Configure(EntityTypeBuilder<VendorCommissionProfile> builder)
    {
        builder.ToTable("vendor_commission_profiles", table =>
        {
            table.HasCheckConstraint(
                "ck_vendor_commission_profiles_tier_reduction",
                "tier_reduction_rate >= 0 AND tier_reduction_rate <= 1");
            table.HasCheckConstraint(
                "ck_vendor_commission_profiles_plan_reduction",
                "plan_reduction_rate >= 0 AND plan_reduction_rate <= 1");
        });

        builder.HasKey(x => x.VendorId);

        builder.Property(x => x.VendorId)
            .HasColumnName("vendor_id")
            .ValueGeneratedNever();

        builder.Property(x => x.CurrentTier)
            .HasColumnName("current_tier")
            .HasMaxLength(VendorCommissionProfile.MaxTierOrPlanLength)
            .IsRequired();

        builder.Property(x => x.TierReductionRate)
            .HasColumnName("tier_reduction_rate")
            .HasPrecision(5, 4)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.TierSourceAggregateVersion)
            .HasColumnName("tier_source_aggregate_version")
            .HasDefaultValue(0L)
            .IsRequired();

        builder.Property(x => x.CurrentPlan)
            .HasColumnName("current_plan")
            .HasMaxLength(VendorCommissionProfile.MaxTierOrPlanLength)
            .IsRequired();

        builder.Property(x => x.PlanReductionRate)
            .HasColumnName("plan_reduction_rate")
            .HasPrecision(5, 4)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.PlanSourceAggregateVersion)
            .HasColumnName("plan_source_aggregate_version")
            .HasDefaultValue(0L)
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();
    }
}
