using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Infrastructure.Persistence;

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => ProductId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.CategoryId)
            .HasColumnName("category_id")
            .HasConversion(id => id.Value, value => CategoryId.From(value))
            .IsRequired();

        builder.ComplexProperty(x => x.Title, title =>
        {
            title.Property(t => t.Ar)
                .HasColumnName("title_ar")
                .HasMaxLength(LocalizedText.DefaultMaxLength)
                .IsRequired();

            title.Property(t => t.En)
                .HasColumnName("title_en")
                .HasMaxLength(LocalizedText.DefaultMaxLength)
                .IsRequired();

            title.Ignore(t => t.IsComplete);
        });

        builder.ComplexProperty(x => x.Description, description =>
        {
            description.Property(d => d.Ar)
                .HasColumnName("description_ar")
                .HasMaxLength(LocalizedText.MaxDescriptionLength);

            description.Property(d => d.En)
                .HasColumnName("description_en")
                .HasMaxLength(LocalizedText.MaxDescriptionLength);

            description.Ignore(d => d.IsComplete);
        });

        builder.Property(x => x.Slug)
            .HasColumnName("slug")
            .HasMaxLength(Product.MaxSlugLength)
            .IsRequired();

        builder.Property(x => x.Brand)
            .HasColumnName("brand")
            .HasMaxLength(Product.MaxBrandLength);

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Ignore(x => x.Attributes);
        builder.Property<Dictionary<string, string>>("_attributes")
            .HasColumnName("attributes")
            .HasColumnType("jsonb")
            .HasConversion(JsonValueConverters.StringDictionaryConverter, JsonValueConverters.StringDictionaryComparer)
            .IsRequired();

        builder.Property(x => x.SubmittedAt)
            .HasColumnName("submitted_at");

        builder.Property(x => x.PublishedAt)
            .HasColumnName("published_at");

        builder.Property(x => x.RejectedAt)
            .HasColumnName("rejected_at");

        builder.Property(x => x.UnpublishedAt)
            .HasColumnName("unpublished_at");

        builder.Property(x => x.ReviewedByUserId)
            .HasColumnName("reviewed_by_user_id");

        builder.Property(x => x.RejectionReason)
            .HasColumnName("rejection_reason")
            .HasMaxLength(Product.MaxReasonLength);

        builder.Property(x => x.UnpublishReason)
            .HasColumnName("unpublish_reason")
            .HasMaxLength(Product.MaxReasonLength);

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.Ignore(x => x.Variants);
        builder.Ignore(x => x.Media);

        builder.HasMany<Variant>("_variants")
            .WithOne()
            .HasForeignKey(v => v.ProductId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation("_variants")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany<ProductMedia>("_media")
            .WithOne()
            .HasForeignKey(m => m.ProductId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation("_media")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => new { x.StoreId, x.Slug })
            .IsUnique()
            .HasDatabaseName("ux_products_store_id_slug");

        builder.HasIndex(x => new { x.CategoryId, x.Status })
            .HasDatabaseName("ix_products_category_id_status");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_products_created_at_id");
    }
}

internal sealed class VariantConfiguration : IEntityTypeConfiguration<Variant>
{
    public void Configure(EntityTypeBuilder<Variant> builder)
    {
        builder.ToTable("variants");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => VariantId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.ProductId)
            .HasColumnName("product_id")
            .HasConversion(id => id.Value, value => ProductId.From(value))
            .IsRequired();

        builder.Property(x => x.Sku)
            .HasColumnName("sku")
            .HasMaxLength(Variant.MaxSkuLength)
            .IsRequired();

        builder.ComplexProperty(x => x.Title, title =>
        {
            title.Property(t => t.Ar)
                .HasColumnName("title_ar")
                .HasMaxLength(LocalizedText.DefaultMaxLength)
                .IsRequired();

            title.Property(t => t.En)
                .HasColumnName("title_en")
                .HasMaxLength(LocalizedText.DefaultMaxLength)
                .IsRequired();

            title.Ignore(t => t.IsComplete);
        });

        builder.Ignore(x => x.Attributes);
        builder.Property<Dictionary<string, string>>("_attributes")
            .HasColumnName("attributes")
            .HasColumnType("jsonb")
            .HasConversion(JsonValueConverters.StringDictionaryConverter, JsonValueConverters.StringDictionaryComparer)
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

        builder.HasIndex(x => new { x.ProductId, x.Sku })
            .IsUnique()
            .HasDatabaseName("ux_variants_product_id_sku");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_variants_created_at_id");
    }
}

internal sealed class ProductMediaConfiguration : IEntityTypeConfiguration<ProductMedia>
{
    public void Configure(EntityTypeBuilder<ProductMedia> builder)
    {
        builder.ToTable("product_media");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => ProductMediaId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.ProductId)
            .HasColumnName("product_id")
            .HasConversion(id => id.Value, value => ProductId.From(value))
            .IsRequired();

        builder.Property(x => x.StorageKey)
            .HasColumnName("storage_key")
            .HasMaxLength(ProductMedia.MaxStorageKeyLength)
            .IsRequired();

        builder.Property(x => x.ContentType)
            .HasColumnName("content_type")
            .HasMaxLength(ProductMedia.MaxContentTypeLength)
            .IsRequired();

        builder.Property(x => x.AltText)
            .HasColumnName("alt_text")
            .HasMaxLength(ProductMedia.MaxAltTextLength);

        builder.Property(x => x.DisplayOrder)
            .HasColumnName("display_order")
            .IsRequired();

        builder.Property(x => x.IsPrimary)
            .HasColumnName("is_primary")
            .IsRequired();

        builder.Property(x => x.UploadedAt)
            .HasColumnName("uploaded_at")
            .IsRequired();

        builder.HasIndex(x => new { x.ProductId, x.DisplayOrder })
            .HasDatabaseName("ix_product_media_product_id_display_order");
    }
}
