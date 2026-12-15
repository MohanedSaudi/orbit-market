using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Infrastructure.Payouts;

internal sealed class PayoutBatchConfiguration : IEntityTypeConfiguration<PayoutBatch>
{
    public void Configure(EntityTypeBuilder<PayoutBatch> builder)
    {
        builder.ToTable("payout_batches");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => PayoutBatchId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.IdempotencyKey)
            .HasColumnName("idempotency_key")
            .HasMaxLength(PayoutBatch.MaxIdempotencyKeyLength)
            .IsRequired();

        builder.Property(x => x.Currency)
            .HasColumnName("currency_code")
            .HasMaxLength(3)
            .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
            .IsRequired();

        builder.ComplexProperty(x => x.TotalAmount, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("total_amount_minor_units").IsRequired();
            money.Property(m => m.Currency)
                .HasColumnName("total_amount_currency_code")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.BuiltBy)
            .HasColumnName("built_by");

        builder.Property(x => x.BuiltAt)
            .HasColumnName("built_at")
            .IsRequired();

        builder.Property(x => x.ReviewedBy)
            .HasColumnName("reviewed_by");

        builder.Property(x => x.ReviewedAt)
            .HasColumnName("reviewed_at");

        builder.Property(x => x.ApprovedBy)
            .HasColumnName("approved_by");

        builder.Property(x => x.ApprovedAt)
            .HasColumnName("approved_at");

        builder.Property(x => x.SendingStartedAt)
            .HasColumnName("sending_started_at");

        builder.Property(x => x.CompletedAt)
            .HasColumnName("completed_at");

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.Ignore(x => x.SkippedVendors);

        builder.HasMany(x => x.Lines)
            .WithOne()
            .HasForeignKey(l => l.PayoutBatchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Navigation(x => x.Lines)
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.IdempotencyKey)
            .IsUnique()
            .HasDatabaseName("ux_payout_batches_idempotency_key");

        builder.HasIndex(x => new { x.BuiltAt, x.Id })
            .HasDatabaseName("ix_payout_batches_built_at_id");
    }
}

internal sealed class PayoutLineConfiguration : IEntityTypeConfiguration<PayoutLine>
{
    public void Configure(EntityTypeBuilder<PayoutLine> builder)
    {
        builder.ToTable("payout_lines");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => PayoutLineId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.PayoutBatchId)
            .HasColumnName("payout_batch_id")
            .HasConversion(id => id.Value, value => PayoutBatchId.From(value))
            .IsRequired();

        builder.Property(x => x.VendorId)
            .HasColumnName("vendor_id")
            .IsRequired();

        builder.Property(x => x.BankAccountId)
            .HasColumnName("bank_account_id")
            .HasConversion(id => id.Value, value => BankAccountId.From(value))
            .IsRequired();

        builder.Property(x => x.MaskedIban)
            .HasColumnName("masked_iban")
            .HasMaxLength(PayoutLine.MaxMaskedIbanLength)
            .IsRequired();

        builder.ComplexProperty(x => x.Amount, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("amount_minor_units").IsRequired();
            money.Property(m => m.Currency)
                .HasColumnName("amount_currency_code")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.LineIdempotencyKey)
            .HasColumnName("line_idempotency_key")
            .HasMaxLength(PayoutLine.MaxLineIdempotencyKeyLength)
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.BankTransferReference)
            .HasColumnName("bank_transfer_reference")
            .HasMaxLength(PayoutLine.MaxBankTransferReferenceLength);

        builder.Property(x => x.LedgerJournalEntryId)
            .HasColumnName("ledger_journal_entry_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? JournalEntryId.From(value.Value) : null);

        builder.Property(x => x.FailureReason)
            .HasColumnName("failure_reason")
            .HasMaxLength(PayoutLine.MaxFailureReasonLength);

        builder.Property(x => x.ProcessedAt)
            .HasColumnName("processed_at");

        builder.HasIndex(x => new { x.PayoutBatchId, x.VendorId })
            .IsUnique()
            .HasDatabaseName("ux_payout_lines_batch_vendor");

        builder.HasIndex(x => x.LineIdempotencyKey)
            .IsUnique()
            .HasDatabaseName("ux_payout_lines_idempotency_key");

        builder.HasIndex(x => x.VendorId)
            .HasDatabaseName("ix_payout_lines_vendor_id");
    }
}
