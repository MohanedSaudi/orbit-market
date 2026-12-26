using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Infrastructure.Ledger;

internal sealed class JournalEntryConfiguration : IEntityTypeConfiguration<JournalEntry>
{
    public void Configure(EntityTypeBuilder<JournalEntry> builder)
    {
        builder.ToTable("journal_entries", table =>
        {
            table.HasCheckConstraint(
                "ck_journal_entries_reversed_entry_pair",
                "(reversed_entry_id IS NULL) = (reversed_entry_posted_at IS NULL)");
        });

        builder.HasKey(x => x.Id);

        builder.HasAlternateKey(x => new { x.PostedAt, x.Id })
            .HasName("ak_journal_entries_posted_at_id");

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => JournalEntryId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.ReferenceType)
            .HasColumnName("reference_type")
            .HasMaxLength(JournalEntry.MaxReferenceTypeLength)
            .IsRequired();

        builder.Property(x => x.ReferenceId)
            .HasColumnName("reference_id")
            .HasMaxLength(JournalEntry.MaxReferenceIdLength)
            .IsRequired();

        builder.Property(x => x.IdempotencyKey)
            .HasColumnName("idempotency_key")
            .HasMaxLength(JournalEntry.MaxIdempotencyKeyLength)
            .IsRequired();

        builder.Property(x => x.Description)
            .HasColumnName("description")
            .HasMaxLength(JournalEntry.MaxDescriptionLength)
            .IsRequired();

        builder.Property(x => x.Currency)
            .HasColumnName("currency_code")
            .HasMaxLength(3)
            .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
            .IsRequired();

        builder.Property(x => x.ReversedEntryId)
            .HasColumnName("reversed_entry_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? JournalEntryId.From(value.Value) : null);

        builder.Property<DateTimeOffset?>("ReversedEntryPostedAt")
            .HasColumnName("reversed_entry_posted_at");

        builder.Property(x => x.PostedAt)
            .HasColumnName("posted_at")
            .IsRequired();

        builder.Ignore(x => x.TotalDebits);
        builder.Ignore(x => x.TotalCredits);

        builder.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey("ReversedEntryPostedAt", nameof(JournalEntry.ReversedEntryId))
            .HasPrincipalKey(nameof(JournalEntry.PostedAt), nameof(JournalEntry.Id))
            .HasConstraintName("fk_journal_entries_reversed_posted_at_id")
            .OnDelete(DeleteBehavior.Restrict);

        builder.Navigation(x => x.Lines)
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.IdempotencyKey)
            .IsUnique()
            .HasDatabaseName("ux_journal_entries_idempotency_key");

        builder.HasIndex(x => x.ReversedEntryId)
            .IsUnique()
            .HasFilter("reversed_entry_id IS NOT NULL")
            .HasDatabaseName("ux_journal_entries_reversed_entry_id");

        builder.HasIndex("ReversedEntryPostedAt", nameof(JournalEntry.ReversedEntryId))
            .HasFilter("reversed_entry_id IS NOT NULL")
            .HasDatabaseName("ix_journal_entries_reversed_posted_at_id");

        builder.HasIndex(x => new { x.ReferenceType, x.ReferenceId })
            .HasDatabaseName("ix_journal_entries_reference");

        builder.HasIndex(x => new { x.PostedAt, x.Id })
            .HasDatabaseName("ix_journal_entries_posted_at_id");
    }
}

internal sealed class JournalLineConfiguration : IEntityTypeConfiguration<JournalLine>
{
    public void Configure(EntityTypeBuilder<JournalLine> builder)
    {
        builder.ToTable("journal_lines", table =>
        {
            table.HasCheckConstraint(
                "ck_journal_lines_single_sided_positive",
                "(debit_minor_units > 0 AND credit_minor_units = 0) OR (credit_minor_units > 0 AND debit_minor_units = 0)");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => JournalLineId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.JournalEntryId)
            .HasColumnName("journal_entry_id")
            .HasConversion(id => id.Value, value => JournalEntryId.From(value))
            .IsRequired();

        builder.Property<DateTimeOffset>("JournalEntryPostedAt")
            .HasColumnName("journal_entry_posted_at")
            .IsRequired();

        builder.Property(x => x.LedgerAccountId)
            .HasColumnName("ledger_account_id")
            .HasConversion(id => id.Value, value => LedgerAccountId.From(value))
            .IsRequired();

        builder.Property(x => x.DebitMinorUnits)
            .HasColumnName("debit_minor_units")
            .IsRequired();

        builder.Property(x => x.CreditMinorUnits)
            .HasColumnName("credit_minor_units")
            .IsRequired();

        builder.Property(x => x.Currency)
            .HasColumnName("currency_code")
            .HasMaxLength(3)
            .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
            .IsRequired();

        builder.Property(x => x.Memo)
            .HasColumnName("memo")
            .HasMaxLength(JournalLine.MaxMemoLength);

        builder.Ignore(x => x.Debit);
        builder.Ignore(x => x.Credit);

        builder.HasOne<JournalEntry>()
            .WithMany(x => x.Lines)
            .HasForeignKey("JournalEntryPostedAt", nameof(JournalLine.JournalEntryId))
            .HasPrincipalKey(nameof(JournalEntry.PostedAt), nameof(JournalEntry.Id))
            .HasConstraintName("fk_journal_lines_entry_posted_at_id")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<LedgerAccount>()
            .WithMany()
            .HasForeignKey(x => x.LedgerAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.JournalEntryId)
            .HasDatabaseName("ix_journal_lines_journal_entry_id");

        builder.HasIndex("JournalEntryPostedAt", nameof(JournalLine.JournalEntryId))
            .HasDatabaseName("ix_journal_lines_entry_posted_at_id");

        builder.HasIndex(x => new { x.LedgerAccountId, x.JournalEntryId })
            .HasDatabaseName("ix_journal_lines_account_entry");
    }
}
