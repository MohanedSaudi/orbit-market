using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Fulfillment.Domain.Shipments;

namespace Orbit.Modules.Fulfillment.Infrastructure.Shipments;

internal sealed class PendingShipmentConfiguration : IEntityTypeConfiguration<PendingShipment>
{
    public void Configure(EntityTypeBuilder<PendingShipment> builder)
    {
        builder.ToTable("pending_shipments");

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => new PendingShipmentId(value))
            .ValueGeneratedNever();

        builder.Property(p => p.SubOrderId).HasColumnName("sub_order_id").IsRequired();
        builder.Property(p => p.OrderGroupId).HasColumnName("order_group_id").IsRequired();
        builder.Property(p => p.BuyerId).HasColumnName("buyer_id").IsRequired();
        builder.Property(p => p.StoreId).HasColumnName("store_id").IsRequired();
        builder.Property(p => p.SourceEventId).HasColumnName("source_event_id").IsRequired();
        builder.Property(p => p.SourceAggregateVersion).HasColumnName("source_aggregate_version").IsRequired();
        builder.Property(p => p.ConfirmedAt).HasColumnName("confirmed_at").IsRequired();
        builder.Property(p => p.MaterializedAt).HasColumnName("materialized_at").IsRequired();
        builder.Property(p => p.BookedAt).HasColumnName("booked_at");

        builder.Property(p => p.BookedShipmentId)
            .HasColumnName("booked_shipment_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? new ShipmentId(value.Value) : null);

        builder.OwnsOne(p => p.ShippingAddress, address =>
        {
            address.Property(a => a.RecipientName)
                .HasColumnName("recipient_name")
                .HasMaxLength(ShippingAddress.MaxRecipientNameLength)
                .IsRequired();
            address.Property(a => a.Phone)
                .HasColumnName("recipient_phone")
                .HasMaxLength(ShippingAddress.MaxPhoneLength)
                .IsRequired();
            address.Property(a => a.Line1)
                .HasColumnName("address_line1")
                .HasMaxLength(ShippingAddress.MaxStreetLineLength)
                .IsRequired();
            address.Property(a => a.Line2)
                .HasColumnName("address_line2")
                .HasMaxLength(ShippingAddress.MaxStreetLineLength);
            address.Property(a => a.City)
                .HasColumnName("address_city")
                .HasMaxLength(ShippingAddress.MaxCityLength)
                .IsRequired();
            address.Property(a => a.GovernorateCode)
                .HasColumnName("address_governorate_code")
                .HasMaxLength(ShippingAddress.MaxGovernorateCodeLength)
                .IsRequired();
            address.Property(a => a.PostalCode)
                .HasColumnName("address_postal_code")
                .HasMaxLength(ShippingAddress.MaxPostalCodeLength);
            address.Property(a => a.CountryCode)
                .HasColumnName("address_country_code")
                .HasMaxLength(2)
                .IsRequired();
        });

        builder.HasIndex(p => p.SubOrderId)
            .IsUnique()
            .HasDatabaseName("ux_pending_shipments_sub_order");

        builder.HasIndex(p => new { p.StoreId, p.MaterializedAt, p.Id })
            .HasDatabaseName("ix_pending_shipments_store_materialized");
    }
}
