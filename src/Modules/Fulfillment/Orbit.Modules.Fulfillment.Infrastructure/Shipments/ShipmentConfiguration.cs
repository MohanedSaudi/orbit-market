using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Fulfillment.Domain.Shipments;

namespace Orbit.Modules.Fulfillment.Infrastructure.Shipments;

internal sealed class ShipmentConfiguration : IEntityTypeConfiguration<Shipment>
{
    public void Configure(EntityTypeBuilder<Shipment> builder)
    {
        builder.ToTable("shipments");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => new ShipmentId(value))
            .ValueGeneratedNever();

        builder.Property(s => s.SubOrderId).HasColumnName("sub_order_id").IsRequired();
        builder.Property(s => s.StoreId).HasColumnName("store_id").IsRequired();
        builder.Property(s => s.Direction).HasColumnName("direction").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(s => s.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(s => s.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(s => s.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.Property(s => s.DeliveredAt).HasColumnName("delivered_at");
        builder.Property(s => s.FailedAt).HasColumnName("failed_at");
        builder.Property(s => s.ReturnReceivedAt).HasColumnName("return_received_at");

        builder.OwnsOne(s => s.TrackingNumber, tracking =>
        {
            tracking.Property(t => t.CarrierCode)
                .HasColumnName("carrier_code")
                .HasMaxLength(TrackingNumber.MaxCarrierCodeLength)
                .IsRequired();

            tracking.Property(t => t.Value)
                .HasColumnName("tracking_number")
                .HasMaxLength(TrackingNumber.MaxValueLength)
                .IsRequired();

            tracking.HasIndex(t => new { t.CarrierCode, t.Value })
                .IsUnique()
                .HasDatabaseName("ux_shipments_carrier_tracking");
        });

        builder.HasMany(s => s.TrackingEvents)
            .WithOne()
            .HasForeignKey(e => e.ShipmentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(s => s.TrackingEvents)
            .HasField("_trackingEvents")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(s => new { s.SubOrderId, s.Direction })
            .IsUnique()
            .HasDatabaseName("ux_shipments_sub_order_direction");

        builder.HasIndex(s => new { s.StoreId, s.CreatedAt, s.Id })
            .HasDatabaseName("ix_shipments_store_created_id");

        builder.Ignore(s => s.DomainEvents);
    }
}

internal sealed class ShipmentTrackingEventConfiguration : IEntityTypeConfiguration<ShipmentTrackingEvent>
{
    public void Configure(EntityTypeBuilder<ShipmentTrackingEvent> builder)
    {
        builder.ToTable("shipment_tracking_events");

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(e => e.ShipmentId)
            .HasColumnName("shipment_id")
            .HasConversion(id => id.Value, value => new ShipmentId(value))
            .IsRequired();

        builder.Property(e => e.ExternalEventId)
            .HasColumnName("external_event_id")
            .HasMaxLength(ShipmentTrackingEvent.MaxExternalEventIdLength)
            .IsRequired();

        builder.Property(e => e.ReportedStatus)
            .HasColumnName("reported_status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(e => e.Location)
            .HasColumnName("location")
            .HasMaxLength(ShipmentTrackingEvent.MaxLocationLength);

        builder.Property(e => e.Description)
            .HasColumnName("description")
            .HasMaxLength(ShipmentTrackingEvent.MaxDescriptionLength);

        builder.Property(e => e.OccurredAt).HasColumnName("occurred_at").IsRequired();
        builder.Property(e => e.RecordedAt).HasColumnName("recorded_at").IsRequired();

        builder.HasIndex(e => new { e.ShipmentId, e.ExternalEventId })
            .IsUnique()
            .HasDatabaseName("ux_shipment_tracking_events_shipment_event");
    }
}
