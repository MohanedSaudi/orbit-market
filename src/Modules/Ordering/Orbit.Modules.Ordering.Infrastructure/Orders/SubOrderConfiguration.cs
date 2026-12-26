using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Infrastructure.Orders;

internal sealed class SubOrderConfiguration : IEntityTypeConfiguration<SubOrder>
{
    public void Configure(EntityTypeBuilder<SubOrder> builder)
    {
        builder.ToTable("sub_orders", table =>
        {
            table.HasCheckConstraint("ck_sub_orders_shipping_non_negative", "shipping_fee_minor_units >= 0");
            table.HasCheckConstraint("ck_sub_orders_subtotal_non_negative", "subtotal_minor_units >= 0");
            table.HasCheckConstraint("ck_sub_orders_total_non_negative", "total_minor_units >= 0");
            table.HasCheckConstraint("ck_sub_orders_return_window_positive", "return_window_days >= 1");
        });

        builder.HasKey(x => x.Id);

        builder.HasAlternateKey(x => new { x.PlacedAt, x.Id })
            .HasName("ak_sub_orders_placed_at_id");

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => SubOrderId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.OrderGroupId)
            .HasColumnName("order_group_id")
            .HasConversion(id => id.Value, value => OrderGroupId.From(value))
            .IsRequired();

        builder.Property(x => x.BuyerId)
            .HasColumnName("buyer_id")
            .IsRequired();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.Currency)
            .HasColumnName("currency_code")
            .HasMaxLength(3)
            .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
            .IsRequired();

        builder.ComplexProperty(x => x.ShippingAddress, address =>
        {
            address.Property(a => a.RecipientName)
                .HasColumnName("shipping_recipient_name")
                .HasMaxLength(Address.MaxRecipientNameLength)
                .IsRequired();

            address.Property(a => a.Phone)
                .HasColumnName("shipping_phone")
                .HasMaxLength(Address.MaxPhoneLength)
                .IsRequired();

            address.Property(a => a.Line1)
                .HasColumnName("shipping_line1")
                .HasMaxLength(Address.MaxStreetLineLength)
                .IsRequired();

            address.Property(a => a.Line2)
                .HasColumnName("shipping_line2")
                .HasMaxLength(Address.MaxStreetLineLength);

            address.Property(a => a.City)
                .HasColumnName("shipping_city")
                .HasMaxLength(Address.MaxCityLength)
                .IsRequired();

            address.Property(a => a.GovernorateCode)
                .HasColumnName("shipping_governorate_code")
                .HasMaxLength(Address.MaxGovernorateCodeLength)
                .IsRequired();

            address.Property(a => a.PostalCode)
                .HasColumnName("shipping_postal_code")
                .HasMaxLength(Address.MaxPostalCodeLength);

            address.Property(a => a.CountryCode)
                .HasColumnName("shipping_country_code")
                .HasMaxLength(2)
                .IsRequired();
        });

        builder.ComplexProperty(x => x.ShippingFee, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("shipping_fee_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("shipping_fee_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.ComplexProperty(x => x.Subtotal, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("subtotal_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("subtotal_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.ComplexProperty(x => x.Total, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("total_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("total_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.ReturnWindowDays).HasColumnName("return_window_days").IsRequired();
        builder.Property(x => x.PlacedAt).HasColumnName("placed_at").IsRequired();
        builder.Property(x => x.ConfirmedAt).HasColumnName("confirmed_at");
        builder.Property(x => x.PackedAt).HasColumnName("packed_at");
        builder.Property(x => x.ShippedAt).HasColumnName("shipped_at");
        builder.Property(x => x.DeliveredAt).HasColumnName("delivered_at");
        builder.Property(x => x.ReturnWindowClosesAt).HasColumnName("return_window_closes_at");
        builder.Property(x => x.CompletedAt).HasColumnName("completed_at");
        builder.Property(x => x.CancelledAt).HasColumnName("cancelled_at");
        builder.Property(x => x.CancellationReason).HasColumnName("cancellation_reason").HasMaxLength(500);
        builder.Property(x => x.ShipmentId).HasColumnName("shipment_id");
        builder.Property(x => x.IsFlaggedForReview).HasColumnName("is_flagged_for_review").HasDefaultValue(false).IsRequired();
        builder.Property(x => x.ReviewFlagReason).HasColumnName("review_flag_reason").HasMaxLength(SubOrder.MaxReviewFlagReasonLength);
        builder.Property(x => x.ReviewFlaggedAt).HasColumnName("review_flagged_at");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.Ignore(x => x.Lines);

        builder.HasMany<OrderLine>("_lines")
            .WithOne()
            .HasForeignKey("SubOrderPlacedAt", nameof(OrderLine.SubOrderId))
            .HasPrincipalKey(nameof(SubOrder.PlacedAt), nameof(SubOrder.Id))
            .HasConstraintName("fk_order_lines_sub_order_placed_at_id")
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation("_lines")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.OrderGroupId)
            .HasDatabaseName("ix_sub_orders_order_group_id");

        builder.HasIndex(x => new { x.BuyerId, x.PlacedAt })
            .HasDatabaseName("ix_sub_orders_buyer_placed_at");

        builder.HasIndex(x => new { x.StoreId, x.Status, x.PlacedAt })
            .HasDatabaseName("ix_sub_orders_store_status_placed_at");

        builder.HasIndex(x => new { x.PlacedAt, x.Id })
            .HasDatabaseName("ix_sub_orders_placed_at_id");
    }
}
