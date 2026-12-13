using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Infrastructure.Disputes;

internal sealed class ChargebackConfiguration : IEntityTypeConfiguration<Chargeback>
{
    public void Configure(EntityTypeBuilder<Chargeback> builder)
    {
        builder.ToTable("chargebacks", table =>
        {
            table.HasCheckConstraint("ck_chargebacks_disputed_amount_positive", "disputed_amount_minor_units > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => ChargebackId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.PaymentIntentId)
            .HasColumnName("payment_intent_id")
            .HasConversion(id => id.Value, value => PaymentIntentId.From(value))
            .IsRequired();

        builder.Property(x => x.OrderGroupId)
            .HasColumnName("order_group_id")
            .IsRequired();

        builder.Property(x => x.SubOrderId)
            .HasColumnName("sub_order_id")
            .IsRequired();

        builder.Property(x => x.VendorId)
            .HasColumnName("vendor_id")
            .IsRequired();

        builder.OwnsOne(x => x.ProviderDisputeReference, reference =>
        {
            reference.Property(r => r.ProviderName)
                .HasColumnName("provider_name")
                .HasMaxLength(ProviderReference.MaxProviderNameLength)
                .IsRequired();

            reference.Property(r => r.TransactionId)
                .HasColumnName("provider_dispute_id")
                .HasMaxLength(ProviderReference.MaxTransactionIdLength)
                .IsRequired();

            reference.HasIndex(r => new { r.ProviderName, r.TransactionId })
                .IsUnique()
                .HasDatabaseName("ux_chargebacks_provider_dispute");
        });

        builder.Navigation(x => x.ProviderDisputeReference).IsRequired();

        builder.ComplexProperty(x => x.DisputedAmount, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("disputed_amount_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("currency_code")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.ReasonCode)
            .HasColumnName("reason_code")
            .HasMaxLength(Chargeback.MaxReasonCodeLength)
            .IsRequired();

        builder.Property(x => x.Reason)
            .HasColumnName("reason")
            .HasMaxLength(Chargeback.MaxReasonLength)
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.HoldJournalEntryId)
            .HasColumnName("hold_journal_entry_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? JournalEntryId.From(value.Value) : null);

        builder.Property(x => x.OpenedAt).HasColumnName("opened_at").IsRequired();
        builder.Property(x => x.EvidenceDueAt).HasColumnName("evidence_due_at");
        builder.Property(x => x.EvidenceSubmittedAt).HasColumnName("evidence_submitted_at");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.HasMany(x => x.Evidences)
            .WithOne()
            .HasForeignKey(e => e.ChargebackId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Navigation(x => x.Evidences)
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.PaymentIntentId)
            .HasDatabaseName("ix_chargebacks_payment_intent_id");

        builder.HasIndex(x => x.SubOrderId)
            .HasDatabaseName("ix_chargebacks_sub_order_id");

        builder.HasIndex(x => new { x.OpenedAt, x.Id })
            .HasDatabaseName("ix_chargebacks_opened_at_id");
    }
}

internal sealed class EvidenceConfiguration : IEntityTypeConfiguration<Evidence>
{
    public void Configure(EntityTypeBuilder<Evidence> builder)
    {
        builder.ToTable("chargeback_evidences");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => EvidenceId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.ChargebackId)
            .HasColumnName("chargeback_id")
            .HasConversion(id => id.Value, value => ChargebackId.From(value))
            .IsRequired();

        builder.Property(x => x.EvidenceType)
            .HasColumnName("evidence_type")
            .HasMaxLength(Evidence.MaxEvidenceTypeLength)
            .IsRequired();

        builder.Property(x => x.Summary)
            .HasColumnName("summary")
            .HasMaxLength(Evidence.MaxSummaryLength)
            .IsRequired();

        builder.Property(x => x.DocumentUri)
            .HasColumnName("document_uri")
            .HasMaxLength(Evidence.MaxDocumentUriLength);

        builder.Property(x => x.SubmittedBy)
            .HasColumnName("submitted_by")
            .IsRequired();

        builder.Property(x => x.SubmittedAt)
            .HasColumnName("submitted_at")
            .IsRequired();

        builder.HasIndex(x => x.ChargebackId)
            .HasDatabaseName("ix_chargeback_evidences_chargeback_id");
    }
}
