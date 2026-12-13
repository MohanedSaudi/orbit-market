using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Infrastructure.Disputes;

internal sealed class SupportRefundRequestConfiguration : IEntityTypeConfiguration<SupportRefundRequest>
{
    public void Configure(EntityTypeBuilder<SupportRefundRequest> builder)
    {
        builder.ToTable("support_refund_requests", table =>
        {
            table.HasCheckConstraint("ck_support_refund_requests_amount_positive", "refund_amount_minor_units > 0");
            table.HasCheckConstraint("ck_support_refund_requests_agent_limit_non_negative", "agent_limit_minor_units >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => SupportRefundRequestId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.PaymentIntentId)
            .HasColumnName("payment_intent_id")
            .HasConversion(id => id.Value, value => PaymentIntentId.From(value))
            .IsRequired();

        builder.Property(x => x.OrderGroupId).HasColumnName("order_group_id").IsRequired();
        builder.Property(x => x.SubOrderId).HasColumnName("sub_order_id").IsRequired();
        builder.Property(x => x.BuyerId).HasColumnName("buyer_id").IsRequired();
        builder.Property(x => x.VendorId).HasColumnName("vendor_id").IsRequired();

        builder.ComplexProperty(x => x.RefundAmount, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("refund_amount_minor_units").IsRequired();
            money.Property(m => m.Currency)
                .HasColumnName("currency_code")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.ComplexProperty(x => x.AgentLimitAtRequest, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("agent_limit_minor_units").IsRequired();
            money.Property(m => m.Currency)
                .HasColumnName("agent_limit_currency_code")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.FundingSource)
            .HasColumnName("funding_source")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.Reason)
            .HasColumnName("reason")
            .HasMaxLength(SupportRefundRequest.MaxReasonLength)
            .IsRequired();

        builder.Property(x => x.RequestedBy).HasColumnName("requested_by").IsRequired();
        builder.Property(x => x.RequestedByRole)
            .HasColumnName("requested_by_role")
            .HasMaxLength(SupportRefundRequest.MaxRoleLength)
            .IsRequired();

        builder.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        builder.Property(x => x.ApprovedByRole)
            .HasColumnName("approved_by_role")
            .HasMaxLength(SupportRefundRequest.MaxRoleLength);
        builder.Property(x => x.ApprovedAt).HasColumnName("approved_at");

        builder.Property(x => x.RejectedBy).HasColumnName("rejected_by");
        builder.Property(x => x.RejectionReason)
            .HasColumnName("rejection_reason")
            .HasMaxLength(SupportRefundRequest.MaxReasonLength);
        builder.Property(x => x.RejectedAt).HasColumnName("rejected_at");

        builder.Property(x => x.RefundJournalEntryId)
            .HasColumnName("refund_journal_entry_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? JournalEntryId.From(value.Value) : null);

        builder.OwnsOne(x => x.RefundProviderReference, reference =>
        {
            reference.Property(r => r.ProviderName)
                .HasColumnName("refund_provider_name")
                .HasMaxLength(ProviderReference.MaxProviderNameLength);

            reference.Property(r => r.TransactionId)
                .HasColumnName("refund_provider_transaction_id")
                .HasMaxLength(ProviderReference.MaxTransactionIdLength);
        });

        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.HasMany(x => x.AuditEntries)
            .WithOne()
            .HasForeignKey(a => a.SupportRefundRequestId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Navigation(x => x.AuditEntries)
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => x.SubOrderId)
            .HasDatabaseName("ix_support_refund_requests_sub_order_id");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_support_refund_requests_created_at_id");
    }
}

internal sealed class SupportRefundAuditEntryConfiguration : IEntityTypeConfiguration<SupportRefundAuditEntry>
{
    public void Configure(EntityTypeBuilder<SupportRefundAuditEntry> builder)
    {
        builder.ToTable("support_refund_audit_entries");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => SupportRefundAuditEntryId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.SupportRefundRequestId)
            .HasColumnName("support_refund_request_id")
            .HasConversion(id => id.Value, value => SupportRefundRequestId.From(value))
            .IsRequired();

        builder.Property(x => x.Action)
            .HasColumnName("action")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.ActorId).HasColumnName("actor_id").IsRequired();

        builder.Property(x => x.ActorRole)
            .HasColumnName("actor_role")
            .HasMaxLength(SupportRefundAuditEntry.MaxRoleLength)
            .IsRequired();

        builder.Property(x => x.Note)
            .HasColumnName("note")
            .HasMaxLength(SupportRefundAuditEntry.MaxNoteLength)
            .IsRequired();

        builder.ComplexProperty(x => x.Amount, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("amount_minor_units").IsRequired();
            money.Property(m => m.Currency)
                .HasColumnName("currency_code")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.FundingSource)
            .HasColumnName("funding_source")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.OccurredAt).HasColumnName("occurred_at").IsRequired();

        builder.HasIndex(x => new { x.SupportRefundRequestId, x.OccurredAt })
            .HasDatabaseName("ix_support_refund_audit_entries_request_occurred_at");
    }
}
