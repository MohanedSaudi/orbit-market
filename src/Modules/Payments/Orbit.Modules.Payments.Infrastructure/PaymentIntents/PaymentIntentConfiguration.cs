using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Infrastructure.PaymentIntents;

internal sealed class PaymentIntentConfiguration : IEntityTypeConfiguration<PaymentIntent>
{
    public void Configure(EntityTypeBuilder<PaymentIntent> builder)
    {
        builder.ToTable("payment_intents", table =>
        {
            table.HasCheckConstraint("ck_payment_intents_amount_positive", "amount_minor_units > 0");
            table.HasCheckConstraint("ck_payment_intents_authorized_non_negative", "authorized_amount_minor_units >= 0");
            table.HasCheckConstraint("ck_payment_intents_captured_bounds", "captured_amount_minor_units >= 0 AND captured_amount_minor_units <= authorized_amount_minor_units");
            table.HasCheckConstraint("ck_payment_intents_refunded_bounds", "refunded_amount_minor_units >= 0 AND refunded_amount_minor_units <= captured_amount_minor_units");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => PaymentIntentId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.OrderGroupId)
            .HasColumnName("order_group_id")
            .IsRequired();

        builder.Property(x => x.BuyerId)
            .HasColumnName("buyer_id")
            .IsRequired();

        builder.Property(x => x.Purpose)
            .HasColumnName("purpose")
            .HasConversion<string>()
            .HasMaxLength(32)
            .HasDefaultValue(PaymentPurpose.OrderCheckout)
            .IsRequired();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id");

        builder.Property(x => x.IdempotencyKey)
            .HasColumnName("idempotency_key")
            .HasMaxLength(PaymentIntent.MaxIdempotencyKeyLength)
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

        builder.ComplexProperty(x => x.AuthorizedAmount, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("authorized_amount_minor_units").IsRequired();
            money.Property(m => m.Currency)
                .HasColumnName("authorized_currency_code")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.ComplexProperty(x => x.CapturedAmount, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("captured_amount_minor_units").IsRequired();
            money.Property(m => m.Currency)
                .HasColumnName("captured_currency_code")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.ComplexProperty(x => x.RefundedAmount, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("refunded_amount_minor_units").IsRequired();
            money.Property(m => m.Currency)
                .HasColumnName("refunded_currency_code")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.CaptureMode)
            .HasColumnName("capture_mode")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.PaymentMethod)
            .HasColumnName("payment_method")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.OwnsOne(x => x.ProviderReference, reference =>
        {
            reference.Property(r => r.ProviderName)
                .HasColumnName("provider_name")
                .HasMaxLength(ProviderReference.MaxProviderNameLength);

            reference.Property(r => r.TransactionId)
                .HasColumnName("provider_transaction_id")
                .HasMaxLength(ProviderReference.MaxTransactionIdLength);
        });

        builder.Property(x => x.FailureReason)
            .HasColumnName("failure_reason")
            .HasMaxLength(PaymentIntent.MaxReasonLength);

        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.AuthorizedAt).HasColumnName("authorized_at");
        builder.Property(x => x.CapturedAt).HasColumnName("captured_at");
        builder.Property(x => x.VoidedAt).HasColumnName("voided_at");
        builder.Property(x => x.FailedAt).HasColumnName("failed_at");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.Ignore(x => x.RemainingCapturableAmount);
        builder.Ignore(x => x.RemainingRefundableAmount);

        builder.HasIndex(x => x.IdempotencyKey)
            .IsUnique()
            .HasDatabaseName("ux_payment_intents_idempotency_key");

        builder.HasIndex(x => x.OrderGroupId)
            .HasDatabaseName("ix_payment_intents_order_group_id");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_payment_intents_created_at_id");
    }
}
