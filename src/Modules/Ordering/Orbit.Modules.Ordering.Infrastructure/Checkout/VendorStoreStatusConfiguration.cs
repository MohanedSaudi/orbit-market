using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Infrastructure.Checkout;

internal sealed class VendorStoreStatusConfiguration : IEntityTypeConfiguration<VendorStoreStatus>
{
    public void Configure(EntityTypeBuilder<VendorStoreStatus> builder)
    {
        builder.ToTable("vendor_store_statuses");

        builder.HasKey(x => x.StoreId);

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .ValueGeneratedNever();

        builder.Property(x => x.IsSuspended)
            .HasColumnName("is_suspended")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(x => x.SuspensionReason)
            .HasColumnName("suspension_reason")
            .HasMaxLength(VendorStoreStatus.MaxReasonLength);

        builder.Property(x => x.SourceAggregateVersion)
            .HasColumnName("source_aggregate_version")
            .HasDefaultValue(0L)
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => x.IsSuspended)
            .HasDatabaseName("ix_vendor_store_statuses_is_suspended");
    }
}
