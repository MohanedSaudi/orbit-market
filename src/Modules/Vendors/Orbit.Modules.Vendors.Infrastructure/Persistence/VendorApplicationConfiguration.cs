using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Infrastructure.Persistence;

internal sealed class VendorApplicationConfiguration : IEntityTypeConfiguration<VendorApplication>
{
    public void Configure(EntityTypeBuilder<VendorApplication> builder)
    {
        builder.ToTable("vendor_applications");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => VendorApplicationId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.ApplicantUserId)
            .HasColumnName("applicant_user_id")
            .IsRequired();

        builder.Property(x => x.BusinessName)
            .HasColumnName("business_name")
            .HasMaxLength(VendorApplication.MaxBusinessNameLength)
            .IsRequired();

        builder.Property(x => x.BusinessNameAr)
            .HasColumnName("business_name_ar")
            .HasMaxLength(VendorApplication.MaxBusinessNameLength);

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.SubmittedAt)
            .HasColumnName("submitted_at");

        builder.Property(x => x.ReviewedAt)
            .HasColumnName("reviewed_at");

        builder.Property(x => x.ReviewedByUserId)
            .HasColumnName("reviewed_by_user_id");

        builder.Property(x => x.RejectionReason)
            .HasColumnName("rejection_reason")
            .HasMaxLength(VendorApplication.MaxRejectionReasonLength);

        builder.Property(x => x.ApprovedStoreId)
            .HasColumnName("approved_store_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? StoreId.From(value.Value) : null);

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.Ignore(x => x.Documents);

        builder.OwnsMany<ApplicationDocument>("_documents", doc =>
        {
            doc.ToTable("application_documents");
            doc.WithOwner().HasForeignKey("vendor_application_id");

            doc.Property<int>("id")
                .HasColumnName("id")
                .ValueGeneratedOnAdd();
            doc.HasKey("id");

            doc.Property(d => d.Type)
                .HasColumnName("document_type")
                .HasConversion<string>()
                .HasMaxLength(64)
                .IsRequired();

            doc.Property(d => d.FileName)
                .HasColumnName("file_name")
                .HasMaxLength(ApplicationDocument.MaxFileNameLength)
                .IsRequired();

            doc.Property(d => d.StorageKey)
                .HasColumnName("storage_key")
                .HasMaxLength(ApplicationDocument.MaxStorageKeyLength)
                .IsRequired();

            doc.Property(d => d.ContentType)
                .HasColumnName("content_type")
                .HasMaxLength(ApplicationDocument.MaxContentTypeLength)
                .IsRequired();

            doc.Property(d => d.UploadedAt)
                .HasColumnName("uploaded_at")
                .IsRequired();

            doc.HasIndex("vendor_application_id", nameof(ApplicationDocument.Type))
                .IsUnique()
                .HasDatabaseName("ux_application_documents_app_id_type");
        });

        builder.Navigation("_documents")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => new { x.ApplicantUserId, x.Status })
            .HasDatabaseName("ix_vendor_applications_applicant_status");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_vendor_applications_created_at_id");
    }
}
