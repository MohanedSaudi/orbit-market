using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Infrastructure.Payouts;

internal sealed class BankAccountConfiguration : IEntityTypeConfiguration<BankAccount>
{
    public void Configure(EntityTypeBuilder<BankAccount> builder)
    {
        builder.ToTable("vendor_bank_accounts");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => BankAccountId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.VendorId)
            .HasColumnName("vendor_id")
            .IsRequired();

        builder.Property(x => x.AccountHolderName)
            .HasColumnName("account_holder_name")
            .HasMaxLength(BankAccount.MaxAccountHolderNameLength)
            .IsRequired();

        builder.Property(x => x.BankName)
            .HasColumnName("bank_name")
            .HasMaxLength(BankAccount.MaxBankNameLength)
            .IsRequired();

        builder.Property(x => x.Iban)
            .HasColumnName("iban")
            .HasMaxLength(BankAccount.MaxIbanLength)
            .IsRequired();

        builder.Property(x => x.SwiftBic)
            .HasColumnName("swift_bic")
            .HasMaxLength(BankAccount.MaxSwiftBicLength);

        builder.Property(x => x.Currency)
            .HasColumnName("currency_code")
            .HasMaxLength(3)
            .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
            .IsRequired();

        builder.Property(x => x.LastChangedByUserId)
            .HasColumnName("last_changed_by_user_id")
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.Property(x => x.CoolingOffUntil)
            .HasColumnName("cooling_off_until")
            .IsRequired();

        builder.HasIndex(x => x.VendorId)
            .IsUnique()
            .HasDatabaseName("ux_vendor_bank_accounts_vendor_id");

        builder.HasIndex(x => x.CoolingOffUntil)
            .HasDatabaseName("ix_vendor_bank_accounts_cooling_off_until");
    }
}
