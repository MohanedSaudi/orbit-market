using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Wallet;

namespace Orbit.Modules.Ads.Infrastructure.Persistence;

internal sealed class AdWalletConfiguration : IEntityTypeConfiguration<AdWallet>
{
    public void Configure(EntityTypeBuilder<AdWallet> builder)
    {
        builder.ToTable("ad_wallets", table =>
        {
            table.HasCheckConstraint("ck_ad_wallets_balance_non_negative", "balance_minor_units >= 0");
            table.HasCheckConstraint("ck_ad_wallets_threshold_non_negative", "low_balance_threshold_minor_units >= 0");
            table.HasCheckConstraint("ck_ad_wallets_currency_match", "balance_currency = low_balance_threshold_currency");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => AdWalletId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.ComplexProperty(x => x.Balance, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("balance_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("balance_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.ComplexProperty(x => x.LowBalanceThreshold, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("low_balance_threshold_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("low_balance_threshold_currency")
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

        builder.HasMany(x => x.Entries)
            .WithOne()
            .HasForeignKey(x => x.WalletId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.Entries)
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.StoreId)
            .IsUnique()
            .HasDatabaseName("ux_ad_wallets_store_id");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_ad_wallets_created_at_id");
    }
}

internal sealed class WalletEntryConfiguration : IEntityTypeConfiguration<WalletEntry>
{
    public void Configure(EntityTypeBuilder<WalletEntry> builder)
    {
        builder.ToTable("wallet_entries", table =>
        {
            table.HasCheckConstraint("ck_wallet_entries_amount_positive", "amount_minor_units > 0");
            table.HasCheckConstraint("ck_wallet_entries_balance_after_non_negative", "balance_after_minor_units >= 0");
            table.HasCheckConstraint("ck_wallet_entries_currency_match", "amount_currency = balance_after_currency");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => WalletEntryId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.WalletId)
            .HasColumnName("wallet_id")
            .HasConversion(id => id.Value, value => AdWalletId.From(value))
            .IsRequired();

        builder.Property(x => x.Direction)
            .HasColumnName("direction")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(x => x.Kind)
            .HasColumnName("kind")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.ComplexProperty(x => x.Amount, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("amount_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("amount_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.ComplexProperty(x => x.BalanceAfter, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("balance_after_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("balance_after_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.Reference)
            .HasColumnName("reference")
            .HasMaxLength(WalletEntry.MaxReferenceLength)
            .IsRequired();

        builder.Property(x => x.OccurredAt)
            .HasColumnName("occurred_at")
            .IsRequired();

        builder.HasIndex(x => new { x.WalletId, x.OccurredAt, x.Id })
            .HasDatabaseName("ix_wallet_entries_wallet_occurred_at_id");
    }
}
