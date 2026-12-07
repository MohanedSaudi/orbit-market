using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Infrastructure.Payouts;

internal sealed class VendorPayoutHoldConfiguration : IEntityTypeConfiguration<VendorPayoutHold>
{
    public void Configure(EntityTypeBuilder<VendorPayoutHold> builder)
    {
        builder.ToTable("vendor_payout_holds");

        builder.HasKey(x => x.VendorId);

        builder.Property(x => x.VendorId)
            .HasColumnName("vendor_id")
            .ValueGeneratedNever();

        builder.Property(x => x.IsHeld)
            .HasColumnName("is_held")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(x => x.Reason)
            .HasColumnName("reason")
            .HasMaxLength(VendorPayoutHold.MaxReasonLength);

        builder.Property(x => x.SourceAggregateVersion)
            .HasColumnName("source_aggregate_version")
            .HasDefaultValue(0L)
            .IsRequired();

        builder.Property(x => x.HeldAt)
            .HasColumnName("held_at");

        builder.Property(x => x.ReinstatedAt)
            .HasColumnName("reinstated_at");

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => x.IsHeld)
            .HasDatabaseName("ix_vendor_payout_holds_is_held");
    }
}
