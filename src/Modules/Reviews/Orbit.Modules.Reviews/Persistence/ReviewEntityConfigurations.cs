using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Orbit.Modules.Reviews.Persistence;

internal sealed class ReviewEntityConfiguration : IEntityTypeConfiguration<Review>
{
    public void Configure(EntityTypeBuilder<Review> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("reviews");
        builder.HasKey(r => r.Id);

        builder.Property(r => r.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => ReviewId.From(value))
            .ValueGeneratedNever();

        builder.Property(r => r.OrderLineId).HasColumnName("order_line_id").IsRequired();
        builder.Property(r => r.SubOrderId).HasColumnName("sub_order_id").IsRequired();
        builder.Property(r => r.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(r => r.VariantId).HasColumnName("variant_id").IsRequired();
        builder.Property(r => r.StoreId).HasColumnName("store_id").IsRequired();
        builder.Property(r => r.BuyerId).HasColumnName("buyer_id");

        builder.Property(r => r.AuthorDisplayName)
            .HasColumnName("author_display_name")
            .HasMaxLength(Review.MaxAuthorNameLength)
            .IsRequired();

        builder.Property(r => r.IsAnonymized).HasColumnName("is_anonymized").IsRequired();
        builder.Property(r => r.Rating).HasColumnName("rating").IsRequired();

        builder.Property(r => r.Title)
            .HasColumnName("title")
            .HasMaxLength(Review.MaxTitleLength)
            .IsRequired();

        builder.Property(r => r.Body)
            .HasColumnName("body")
            .HasMaxLength(Review.MaxBodyLength)
            .IsRequired();

        builder.Property(r => r.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(r => r.ModerationReason)
            .HasColumnName("moderation_reason")
            .HasMaxLength(Review.MaxModerationReasonLength);

        builder.Property(r => r.ModeratedByUserId).HasColumnName("moderated_by_user_id");
        builder.Property(r => r.ModeratedAtUtc).HasColumnName("moderated_at_utc");
        builder.Property(r => r.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
        builder.Property(r => r.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
        builder.Property(r => r.DeletedAtUtc).HasColumnName("deleted_at_utc");

        builder.HasIndex(r => r.OrderLineId)
            .IsUnique()
            .HasDatabaseName("ix_reviews_order_line_id");

        builder.HasIndex(r => new { r.ProductId, r.Status, r.CreatedAtUtc, r.Id })
            .HasDatabaseName("ix_reviews_product_status_created_id");

        builder.HasIndex(r => r.BuyerId)
            .HasDatabaseName("ix_reviews_buyer_id");
    }
}

internal sealed class DeliveredOrderLineConfiguration : IEntityTypeConfiguration<DeliveredOrderLine>
{
    public void Configure(EntityTypeBuilder<DeliveredOrderLine> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("delivered_order_lines");
        builder.HasKey(d => d.OrderLineId);

        builder.Property(d => d.OrderLineId).HasColumnName("order_line_id").ValueGeneratedNever();
        builder.Property(d => d.SubOrderId).HasColumnName("sub_order_id").IsRequired();
        builder.Property(d => d.BuyerId).HasColumnName("buyer_id");
        builder.Property(d => d.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(d => d.VariantId).HasColumnName("variant_id").IsRequired();
        builder.Property(d => d.StoreId).HasColumnName("store_id").IsRequired();
        builder.Property(d => d.DeliveredAtUtc).HasColumnName("delivered_at_utc").IsRequired();
        builder.Property(d => d.RecordedAtUtc).HasColumnName("recorded_at_utc").IsRequired();

        builder.HasIndex(d => d.SubOrderId).HasDatabaseName("ix_delivered_order_lines_sub_order_id");
        builder.HasIndex(d => d.BuyerId).HasDatabaseName("ix_delivered_order_lines_buyer_id");
    }
}
