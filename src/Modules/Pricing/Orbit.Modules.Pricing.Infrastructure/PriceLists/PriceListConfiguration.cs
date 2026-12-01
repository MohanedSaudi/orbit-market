using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Infrastructure.PriceLists;

internal sealed class PriceListConfiguration : IEntityTypeConfiguration<PriceList>
{
    public void Configure(EntityTypeBuilder<PriceList> builder)
    {
        builder.ToTable("price_lists", table =>
        {
            table.HasCheckConstraint("ck_price_lists_flat_shipping_non_negative", "flat_shipping_minor_units >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => PriceListId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.Name)
            .HasColumnName("name")
            .HasMaxLength(120)
            .IsRequired();

        builder.Property(x => x.Currency)
            .HasColumnName("currency_code")
            .HasMaxLength(3)
            .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
            .IsRequired();

        builder.Property(x => x.IsDefault)
            .HasColumnName("is_default")
            .IsRequired();

        builder.ComplexProperty(x => x.FlatShippingFee, shipping =>
        {
            shipping.Property(m => m.MinorUnits)
                .HasColumnName("flat_shipping_minor_units")
                .IsRequired();

            shipping.Property(m => m.Currency)
                .HasColumnName("flat_shipping_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.Ignore(x => x.Entries);

        builder.HasMany<PriceEntry>("_entries")
            .WithOne()
            .HasForeignKey(entry => entry.PriceListId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation("_entries")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.StoreId)
            .HasFilter("is_default = true")
            .IsUnique()
            .HasDatabaseName("ux_price_lists_store_default");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_price_lists_created_at_id");
    }
}

internal sealed class PriceEntryConfiguration : IEntityTypeConfiguration<PriceEntry>
{
    public void Configure(EntityTypeBuilder<PriceEntry> builder)
    {
        builder.ToTable("price_entries", table =>
        {
            table.HasCheckConstraint("ck_price_entries_unit_price_non_negative", "unit_price_minor_units >= 0");
            table.HasCheckConstraint("ck_price_entries_tax_rate_valid", "tax_rate >= 0 AND tax_rate < 1");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => PriceEntryId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.PriceListId)
            .HasColumnName("price_list_id")
            .HasConversion(id => id.Value, value => PriceListId.From(value))
            .IsRequired();

        builder.Property(x => x.SkuId)
            .HasColumnName("sku_id")
            .HasConversion(id => id.Value, value => SkuId.From(value))
            .IsRequired();

        builder.Property(x => x.CategoryId)
            .HasColumnName("category_id")
            .IsRequired();

        builder.Property(x => x.SkuCode)
            .HasColumnName("sku_code")
            .HasMaxLength(64)
            .IsRequired();

        builder.ComplexProperty(x => x.UnitPrice, price =>
        {
            price.Property(m => m.MinorUnits)
                .HasColumnName("unit_price_minor_units")
                .IsRequired();

            price.Property(m => m.Currency)
                .HasColumnName("unit_price_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.TaxRate)
            .HasColumnName("tax_rate")
            .HasPrecision(5, 4)
            .IsRequired();

        builder.Property(x => x.IsPriced)
            .HasColumnName("is_priced")
            .IsRequired();

        builder.OwnsOne(x => x.EffectiveWindow, window =>
        {
            window.Property(r => r.Start)
                .HasColumnName("effective_start");

            window.Property(r => r.End)
                .HasColumnName("effective_end");
        });

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => new { x.PriceListId, x.SkuId })
            .IsUnique()
            .HasDatabaseName("ux_price_entries_price_list_id_sku_id");

        builder.HasIndex(x => x.SkuId)
            .HasDatabaseName("ix_price_entries_sku_id");
    }
}
