using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Infrastructure.Ledger;

internal sealed class LedgerAccountConfiguration : IEntityTypeConfiguration<LedgerAccount>
{
    public void Configure(EntityTypeBuilder<LedgerAccount> builder)
    {
        builder.ToTable("ledger_accounts");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => LedgerAccountId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.Code)
            .HasColumnName("code")
            .HasMaxLength(LedgerAccount.MaxCodeLength)
            .IsRequired();

        builder.Property(x => x.Name)
            .HasColumnName("name")
            .HasMaxLength(LedgerAccount.MaxNameLength)
            .IsRequired();

        builder.Property(x => x.AccountType)
            .HasColumnName("account_type")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.Currency)
            .HasColumnName("currency_code")
            .HasMaxLength(3)
            .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
            .IsRequired();

        builder.Property(x => x.OwnerId)
            .HasColumnName("owner_id");

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.HasIndex(x => x.Code)
            .IsUnique()
            .HasDatabaseName("ux_ledger_accounts_code");

        builder.HasIndex(x => new { x.OwnerId, x.AccountType, x.Currency })
            .HasDatabaseName("ix_ledger_accounts_owner_type_currency");
    }
}
