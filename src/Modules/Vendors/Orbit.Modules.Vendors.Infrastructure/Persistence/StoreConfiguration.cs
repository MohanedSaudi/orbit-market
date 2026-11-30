using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Infrastructure.Persistence;

internal sealed class StoreConfiguration : IEntityTypeConfiguration<Store>
{
    public void Configure(EntityTypeBuilder<Store> builder)
    {
        builder.ToTable("stores");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => StoreId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.ApplicationId)
            .HasColumnName("application_id")
            .HasConversion(id => id.Value, value => VendorApplicationId.From(value))
            .IsRequired();

        builder.Property(x => x.Name)
            .HasColumnName("name")
            .HasMaxLength(Store.MaxNameLength)
            .IsRequired();

        builder.Property(x => x.NameAr)
            .HasColumnName("name_ar")
            .HasMaxLength(Store.MaxNameLength);

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.ComplexProperty(x => x.Settings, settings =>
        {
            settings.Property(s => s.ReturnPolicy)
                .HasColumnName("return_policy")
                .HasMaxLength(StoreSettings.MaxPolicyLength);

            settings.Property(s => s.ShippingPolicy)
                .HasColumnName("shipping_policy")
                .HasMaxLength(StoreSettings.MaxPolicyLength);

            settings.Property(s => s.SupportEmail)
                .HasColumnName("support_email")
                .HasMaxLength(StoreSettings.MaxSupportEmailLength);

            settings.Property(s => s.SupportPhone)
                .HasColumnName("support_phone")
                .HasMaxLength(StoreSettings.MaxSupportPhoneLength);
        });

        builder.Property(x => x.SuspensionReason)
            .HasColumnName("suspension_reason")
            .HasMaxLength(Store.MaxSuspensionReasonLength);

        builder.Property(x => x.SuspendedAt)
            .HasColumnName("suspended_at");

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.Ignore(x => x.IsActive);
        builder.Ignore(x => x.Members);

        builder.HasMany<StoreMember>("_members")
            .WithOne()
            .HasForeignKey(m => m.StoreId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation("_members")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.ApplicationId)
            .IsUnique()
            .HasDatabaseName("ux_stores_application_id");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_stores_created_at_id");
    }
}

internal sealed class StoreMemberConfiguration : IEntityTypeConfiguration<StoreMember>
{
    public void Configure(EntityTypeBuilder<StoreMember> builder)
    {
        builder.ToTable("store_members");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => StoreMemberId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .HasConversion(id => id.Value, value => StoreId.From(value))
            .IsRequired();

        builder.Property(x => x.UserId)
            .HasColumnName("user_id");

        builder.Property(x => x.Email)
            .HasColumnName("email")
            .HasMaxLength(StoreMember.MaxEmailLength)
            .IsRequired();

        builder.Property(x => x.Role)
            .HasColumnName("role")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.InvitedAt)
            .HasColumnName("invited_at")
            .IsRequired();

        builder.Property(x => x.AcceptedAt)
            .HasColumnName("accepted_at");

        builder.HasIndex(x => new { x.StoreId, x.Email })
            .IsUnique()
            .HasDatabaseName("ux_store_members_store_id_email");

        builder.HasIndex(x => new { x.StoreId, x.UserId })
            .IsUnique()
            .HasDatabaseName("ux_store_members_store_id_user_id")
            .HasFilter("user_id IS NOT NULL");
    }
}
