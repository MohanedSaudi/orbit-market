using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Carts;

namespace Orbit.Modules.Ordering.Infrastructure.Carts;

internal sealed class CartConfiguration : IEntityTypeConfiguration<Cart>
{
    public void Configure(EntityTypeBuilder<Cart> builder)
    {
        builder.ToTable("carts", table =>
        {
            table.HasCheckConstraint(
                "ck_carts_owner_present",
                "buyer_id IS NOT NULL OR guest_token IS NOT NULL");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => CartId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.BuyerId)
            .HasColumnName("buyer_id");

        builder.Property(x => x.GuestToken)
            .HasColumnName("guest_token")
            .HasMaxLength(128);

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(24)
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.Property(x => x.ExpiresAt)
            .HasColumnName("expires_at")
            .IsRequired();

        builder.Ignore(x => x.Items);
        builder.Ignore(x => x.IsGuest);

        builder.HasMany<CartItem>("_items")
            .WithOne()
            .HasForeignKey(item => item.CartId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation("_items")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.BuyerId)
            .HasFilter("status = 'Active' AND buyer_id IS NOT NULL")
            .IsUnique()
            .HasDatabaseName("ux_carts_active_buyer");

        builder.HasIndex(x => x.GuestToken)
            .HasFilter("status = 'Active' AND guest_token IS NOT NULL")
            .IsUnique()
            .HasDatabaseName("ux_carts_active_guest");

        builder.HasIndex(x => new { x.Status, x.ExpiresAt })
            .HasDatabaseName("ix_carts_status_expires_at");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_carts_created_at_id");
    }
}

internal sealed class CartItemConfiguration : IEntityTypeConfiguration<CartItem>
{
    public void Configure(EntityTypeBuilder<CartItem> builder)
    {
        builder.ToTable("cart_items", table =>
        {
            table.HasCheckConstraint(
                "ck_cart_items_quantity_range",
                $"quantity >= 1 AND quantity <= {Cart.MaxQuantityPerLine}");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => CartItemId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.CartId)
            .HasColumnName("cart_id")
            .HasConversion(id => id.Value, value => CartId.From(value))
            .IsRequired();

        builder.Property(x => x.SkuId)
            .HasColumnName("sku_id")
            .IsRequired();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.Quantity)
            .HasColumnName("quantity")
            .HasConversion(q => q.Value, v => Quantity.Create(v).Value)
            .IsRequired();

        builder.Property(x => x.AddedAt)
            .HasColumnName("added_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => new { x.CartId, x.SkuId })
            .IsUnique()
            .HasDatabaseName("ux_cart_items_cart_id_sku_id");
    }
}
