using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Infrastructure.Orders;

internal sealed class OrderLineConfiguration : IEntityTypeConfiguration<OrderLine>
{
    public void Configure(EntityTypeBuilder<OrderLine> builder)
    {
        builder.ToTable("order_lines", table =>
        {
            table.HasCheckConstraint("ck_order_lines_quantity_positive", "quantity >= 1");
            table.HasCheckConstraint("ck_order_lines_gross_non_negative", "gross_amount_minor_units >= 0");
            table.HasCheckConstraint("ck_order_lines_discount_non_negative", "discount_amount_minor_units >= 0");
            table.HasCheckConstraint("ck_order_lines_net_non_negative", "net_amount_minor_units >= 0");
            table.HasCheckConstraint("ck_order_lines_tax_rate_valid", "tax_rate >= 0 AND tax_rate < 1");
            table.HasCheckConstraint("ck_order_lines_commission_rate_valid", "commission_rate >= 0 AND commission_rate <= 1");
            table.HasCheckConstraint("ck_order_lines_min_item_commission_fee_non_negative", "min_item_commission_fee_minor_units >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => OrderLineId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.SubOrderId)
            .HasColumnName("sub_order_id")
            .HasConversion(id => id.Value, value => SubOrderId.From(value))
            .IsRequired();

        builder.Property<DateTimeOffset>("SubOrderPlacedAt")
            .HasColumnName("sub_order_placed_at")
            .IsRequired();

        builder.Property(x => x.SkuId)
            .HasColumnName("sku_id")
            .IsRequired();

        builder.Property(x => x.SkuCode)
            .HasColumnName("sku_code")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(x => x.Quantity)
            .HasColumnName("quantity")
            .HasConversion(q => q.Value, v => Quantity.Create(v).Value)
            .IsRequired();

        builder.ComplexProperty(x => x.PriceSnapshot, snap =>
        {
            snap.ComplexProperty(p => p.UnitPrice, m =>
            {
                m.Property(x => x.MinorUnits).HasColumnName("unit_price_minor_units").IsRequired();
                m.Property(x => x.Currency)
                    .HasColumnName("unit_price_currency")
                    .HasMaxLength(3)
                    .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                    .IsRequired();
            });

            snap.ComplexProperty(p => p.GrossAmount, m =>
            {
                m.Property(x => x.MinorUnits).HasColumnName("gross_amount_minor_units").IsRequired();
                m.Property(x => x.Currency)
                    .HasColumnName("gross_amount_currency")
                    .HasMaxLength(3)
                    .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                    .IsRequired();
            });

            snap.ComplexProperty(p => p.DiscountAmount, m =>
            {
                m.Property(x => x.MinorUnits).HasColumnName("discount_amount_minor_units").IsRequired();
                m.Property(x => x.Currency)
                    .HasColumnName("discount_amount_currency")
                    .HasMaxLength(3)
                    .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                    .IsRequired();
            });

            snap.ComplexProperty(p => p.NetAmount, m =>
            {
                m.Property(x => x.MinorUnits).HasColumnName("net_amount_minor_units").IsRequired();
                m.Property(x => x.Currency)
                    .HasColumnName("net_amount_currency")
                    .HasMaxLength(3)
                    .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                    .IsRequired();
            });

            snap.Property(p => p.TaxRate)
                .HasColumnName("tax_rate")
                .HasPrecision(5, 4)
                .IsRequired();

            snap.ComplexProperty(p => p.TaxAmount, m =>
            {
                m.Property(x => x.MinorUnits).HasColumnName("tax_amount_minor_units").IsRequired();
                m.Property(x => x.Currency)
                    .HasColumnName("tax_amount_currency")
                    .HasMaxLength(3)
                    .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                    .IsRequired();
            });

            snap.Property(p => p.CommissionRate)
                .HasColumnName("commission_rate")
                .HasPrecision(5, 4)
                .IsRequired();

            snap.Property(p => p.MinItemCommissionFeeMinorUnits)
                .HasColumnName("min_item_commission_fee_minor_units")
                .HasDefaultValue(0L)
                .IsRequired();

            snap.Property(p => p.PricedAt)
                .HasColumnName("priced_at")
                .IsRequired();
        });

        builder.Property(x => x.IsCancelled).HasColumnName("is_cancelled").IsRequired();
        builder.Property(x => x.CancelledAt).HasColumnName("cancelled_at");
        builder.Property(x => x.CancellationReason).HasColumnName("cancellation_reason").HasMaxLength(500);

        builder.Ignore(x => x.LineTotal);
        builder.Ignore(x => x.ActiveTotal);

        builder.HasIndex(x => x.SubOrderId)
            .HasDatabaseName("ix_order_lines_sub_order_id");

        builder.HasIndex("SubOrderPlacedAt", nameof(OrderLine.SubOrderId))
            .HasDatabaseName("ix_order_lines_sub_order_placed_at_id");

        builder.HasIndex(x => x.SkuId)
            .HasDatabaseName("ix_order_lines_sku_id");
    }
}
