using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;

namespace Orbit.Modules.Ordering.Infrastructure.Returns;

internal sealed class ReturnRequestConfiguration : IEntityTypeConfiguration<ReturnRequest>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<ReturnRequest> builder)
    {
        builder.ToTable("return_requests", table =>
        {
            table.HasCheckConstraint(
                "ck_return_requests_max_refundable_positive",
                "max_refundable_minor_units > 0");
            table.HasCheckConstraint(
                "ck_return_requests_refund_bounds",
                "refund_minor_units IS NULL OR (refund_minor_units > 0 AND refund_minor_units <= max_refundable_minor_units)");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => ReturnRequestId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.SubOrderId)
            .HasColumnName("sub_order_id")
            .HasConversion(id => id.Value, value => SubOrderId.From(value))
            .IsRequired();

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

        builder.Property(x => x.Reason)
            .HasColumnName("reason")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.Details)
            .HasColumnName("details")
            .HasMaxLength(ReturnRequest.MaxDetailsLength);

        ValueConverter<IReadOnlyList<string>, string> photosConverter = new(
            photos => JsonSerializer.Serialize(photos, JsonOptions),
            json => string.IsNullOrWhiteSpace(json)
                ? Array.Empty<string>()
                : (JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? new List<string>()));

        ValueComparer<IReadOnlyList<string>> photosComparer = new(
            (left, right) => ReferenceEquals(left, right)
                || (left != null && right != null && left.SequenceEqual(right, StringComparer.Ordinal)),
            photos => photos.Aggregate(0, (hash, url) => HashCode.Combine(hash, StringComparer.Ordinal.GetHashCode(url))),
            photos => photos.ToArray());

        builder.Property(x => x.PhotoUrls)
            .HasColumnName("photo_urls")
            .HasColumnType("jsonb")
            .HasConversion(photosConverter, photosComparer)
            .IsRequired();

        builder.Property(x => x.Currency)
            .HasColumnName("currency_code")
            .HasMaxLength(3)
            .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
            .IsRequired();

        builder.ComplexProperty(x => x.MaxRefundableAmount, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("max_refundable_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("max_refundable_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.OwnsOne(x => x.RefundAmount, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("refund_minor_units");

            money.Property(m => m.Currency)
                .HasColumnName("refund_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value);
        });

        builder.Property(x => x.RequestedAt).HasColumnName("requested_at").IsRequired();
        builder.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        builder.Property(x => x.ApprovedByUserId).HasColumnName("approved_by_user_id");
        builder.Property(x => x.RejectedAt).HasColumnName("rejected_at");
        builder.Property(x => x.RejectedByUserId).HasColumnName("rejected_by_user_id");
        builder.Property(x => x.RejectionReason).HasColumnName("rejection_reason").HasMaxLength(ReturnRequest.MaxReasonLength);
        builder.Property(x => x.CompletedAt).HasColumnName("completed_at");
        builder.Property(x => x.CompletedByUserId).HasColumnName("completed_by_user_id");
        builder.Property(x => x.ResolutionNote).HasColumnName("resolution_note").HasMaxLength(ReturnRequest.MaxReasonLength);
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        // Enforces at most one active or completed ReturnRequest per SubOrder (single ReturnCompleted trigger)
        builder.HasIndex(x => x.SubOrderId)
            .HasDatabaseName("ux_return_requests_sub_order_active")
            .IsUnique()
            .HasFilter("status <> 'Rejected'");

        builder.HasIndex(x => new { x.StoreId, x.Status, x.RequestedAt })
            .HasDatabaseName("ix_return_requests_store_status_requested_at");

        builder.HasIndex(x => new { x.BuyerId, x.RequestedAt })
            .HasDatabaseName("ix_return_requests_buyer_requested_at");

        builder.HasIndex(x => new { x.RequestedAt, x.Id })
            .HasDatabaseName("ix_return_requests_requested_at_id");
    }
}
