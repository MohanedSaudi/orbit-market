using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Infrastructure.Persistence;

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("categories");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => CategoryId.From(value))
            .ValueGeneratedNever();

        builder.ComplexProperty(x => x.Name, name =>
        {
            name.Property(n => n.Ar)
                .HasColumnName("name_ar")
                .HasMaxLength(LocalizedText.DefaultMaxLength)
                .IsRequired();

            name.Property(n => n.En)
                .HasColumnName("name_en")
                .HasMaxLength(LocalizedText.DefaultMaxLength)
                .IsRequired();

            name.Ignore(n => n.IsComplete);
        });

        builder.Property(x => x.Slug)
            .HasColumnName("slug")
            .HasMaxLength(Category.MaxSlugLength)
            .IsRequired();

        builder.Property(x => x.ParentId)
            .HasColumnName("parent_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? CategoryId.From(value.Value) : null);

        builder.Property(x => x.AttributeTemplate)
            .HasColumnName("attribute_template")
            .HasColumnType("jsonb")
            .HasConversion(JsonValueConverters.AttributeTemplateConverter, JsonValueConverters.AttributeTemplateComparer)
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

        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(x => x.ParentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.Slug)
            .IsUnique()
            .HasDatabaseName("ux_categories_slug");

        builder.HasIndex(x => x.ParentId)
            .HasDatabaseName("ix_categories_parent_id");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_categories_created_at_id");
    }
}
