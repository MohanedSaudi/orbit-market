using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Infrastructure.Checkout;

internal sealed class OrderGroupConfiguration : IEntityTypeConfiguration<OrderGroup>
{
    public void Configure(EntityTypeBuilder<OrderGroup> builder)
    {
        builder.ToTable("order_groups", table =>
        {
            table.HasCheckConstraint("ck_order_groups_grand_total_non_negative", "grand_total_minor_units >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => OrderGroupId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.BuyerId)
            .HasColumnName("buyer_id")
            .IsRequired();

        builder.Property(x => x.CartId)
            .HasColumnName("cart_id")
            .HasConversion(id => id.Value, value => CartId.From(value))
            .IsRequired();

        builder.Property(x => x.IdempotencyKey)
            .HasColumnName("idempotency_key")
            .HasMaxLength(128)
            .IsRequired();

        builder.Property(x => x.Step)
            .HasColumnName("step")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.Currency)
            .HasColumnName("currency_code")
            .HasMaxLength(3)
            .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
            .IsRequired();

        builder.ComplexProperty(x => x.GrandTotal, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("grand_total_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("grand_total_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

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

        builder.Property(x => x.PriceSnapshotId)
            .HasColumnName("price_snapshot_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? PriceSnapshotId.From(value.Value) : null);

        builder.Property(x => x.PricingSnapshot)
            .HasColumnName("pricing_snapshot")
            .HasColumnType("jsonb")
            .HasConversion(
                snapshot => snapshot == null ? null : JsonSerializer.Serialize(snapshot, (JsonSerializerOptions?)null),
                json => string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<CheckoutPricingSnapshot>(json, (JsonSerializerOptions?)null));

        builder.Property(x => x.CouponCode)
            .HasColumnName("coupon_code")
            .HasMaxLength(64);

        builder.Property(x => x.PaymentIntentId)
            .HasColumnName("payment_intent_id");

        builder.Property(x => x.StartedAt).HasColumnName("started_at").IsRequired();
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at").IsRequired();
        builder.Property(x => x.PricedAt).HasColumnName("priced_at");
        builder.Property(x => x.StockReservedAt).HasColumnName("stock_reserved_at");
        builder.Property(x => x.PaymentInitiatedAt).HasColumnName("payment_initiated_at");
        builder.Property(x => x.CompletedAt).HasColumnName("completed_at");
        builder.Property(x => x.CompensationStartedAt).HasColumnName("compensation_started_at");
        builder.Property(x => x.StockReleasedAt).HasColumnName("stock_released_at");
        builder.Property(x => x.CouponRevertedAt).HasColumnName("coupon_reverted_at");
        builder.Property(x => x.PaymentVoidedAt).HasColumnName("payment_voided_at");
        builder.Property(x => x.RejectedAt).HasColumnName("rejected_at");
        builder.Property(x => x.FailureReason).HasColumnName("failure_reason").HasMaxLength(500);
        builder.Property(x => x.IsExpiredFailure).HasColumnName("is_expired_failure").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.Ignore(x => x.ReservationIds);
        builder.Ignore(x => x.SubOrderIds);

        builder.Property<List<Guid>>("StoredReservationIds")
            .HasColumnName("reservation_ids")
            .HasColumnType("jsonb")
            .HasConversion(
                list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                json => string.IsNullOrEmpty(json) ? new List<Guid>() : JsonSerializer.Deserialize<List<Guid>>(json, (JsonSerializerOptions?)null) ?? new List<Guid>(),
                new ValueComparer<List<Guid>>(
                    (left, right) => left != null && right != null && left.SequenceEqual(right),
                    list => list.Aggregate(0, (hash, value) => HashCode.Combine(hash, value)),
                    list => new List<Guid>(list)))
            .IsRequired();

        builder.Property<List<SubOrderId>>("StoredSubOrderIds")
            .HasColumnName("sub_order_ids")
            .HasColumnType("jsonb")
            .HasConversion(
                list => JsonSerializer.Serialize(list.Select(id => id.Value), (JsonSerializerOptions?)null),
                json => string.IsNullOrEmpty(json)
                    ? new List<SubOrderId>()
                    : (JsonSerializer.Deserialize<List<Guid>>(json, (JsonSerializerOptions?)null) ?? new List<Guid>())
                        .Select(SubOrderId.From)
                        .ToList(),
                new ValueComparer<List<SubOrderId>>(
                    (left, right) => left != null && right != null && left.SequenceEqual(right),
                    list => list.Aggregate(0, (hash, value) => HashCode.Combine(hash, value)),
                    list => new List<SubOrderId>(list)))
            .IsRequired();

        builder.HasIndex(x => x.IdempotencyKey)
            .IsUnique()
            .HasDatabaseName("ux_order_groups_idempotency_key");

        builder.HasIndex(x => new { x.BuyerId, x.StartedAt })
            .HasDatabaseName("ix_order_groups_buyer_started_at");

        builder.HasIndex(x => new { x.StartedAt, x.Id })
            .HasDatabaseName("ix_order_groups_started_at_id");
    }
}
