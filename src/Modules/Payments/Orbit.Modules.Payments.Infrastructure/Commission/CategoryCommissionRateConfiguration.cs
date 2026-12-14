using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Commission;

namespace Orbit.Modules.Payments.Infrastructure.Commission;

internal sealed class CategoryCommissionRateConfiguration : IEntityTypeConfiguration<CategoryCommissionRate>
{
    public void Configure(EntityTypeBuilder<CategoryCommissionRate> builder)
    {
        builder.ToTable("category_commission_rates", table =>
        {
            table.HasCheckConstraint("ck_category_commission_rates_base_rate", "base_rate >= 0 AND base_rate <= 1");
            table.HasCheckConstraint("ck_category_commission_rates_min_item_fee", "min_item_fee_minor_units >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => CategoryCommissionRateId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.CategoryId)
            .HasColumnName("category_id")
            .IsRequired();

        builder.Property(x => x.CategoryName)
            .HasColumnName("category_name")
            .HasMaxLength(CategoryCommissionRate.MaxCategoryNameLength);

        builder.Property(x => x.BaseRate)
            .HasColumnName("base_rate")
            .HasPrecision(5, 4)
            .IsRequired();

        builder.ComplexProperty(x => x.MinItemFee, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("min_item_fee_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("min_item_fee_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.UpdatedBy)
            .HasColumnName("updated_by")
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => x.CategoryId)
            .IsUnique()
            .HasDatabaseName("ux_category_commission_rates_category_id");
    }
}
