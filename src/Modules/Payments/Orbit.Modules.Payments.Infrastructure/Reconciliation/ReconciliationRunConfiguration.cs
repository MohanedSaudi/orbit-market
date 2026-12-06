using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Reconciliation;

namespace Orbit.Modules.Payments.Infrastructure.Reconciliation;

internal sealed class ReconciliationRunConfiguration : IEntityTypeConfiguration<ReconciliationRun>
{
    public void Configure(EntityTypeBuilder<ReconciliationRun> builder)
    {
        builder.ToTable("reconciliation_runs");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => ReconciliationRunId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.ReportDate)
            .HasColumnName("report_date")
            .IsRequired();

        builder.Property(x => x.ProviderName)
            .HasColumnName("provider_name")
            .HasMaxLength(ReconciliationRun.MaxProviderNameLength)
            .IsRequired();

        builder.Property(x => x.Currency)
            .HasColumnName("currency_code")
            .HasMaxLength(3)
            .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.LedgerItemCount)
            .HasColumnName("ledger_item_count")
            .IsRequired();

        builder.Property(x => x.ProviderItemCount)
            .HasColumnName("provider_item_count")
            .IsRequired();

        builder.Property(x => x.LedgerNetMinorUnits)
            .HasColumnName("ledger_net_minor_units")
            .IsRequired();

        builder.Property(x => x.ProviderNetMinorUnits)
            .HasColumnName("provider_net_minor_units")
            .IsRequired();

        builder.Property(x => x.ExecutedAt)
            .HasColumnName("executed_at")
            .IsRequired();

        builder.HasMany(x => x.Discrepancies)
            .WithOne()
            .HasForeignKey(d => d.ReconciliationRunId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Navigation(x => x.Discrepancies)
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => new { x.ReportDate, x.ProviderName, x.Currency })
            .IsUnique()
            .HasDatabaseName("ux_reconciliation_runs_date_provider_currency");

        builder.HasIndex(x => new { x.ExecutedAt, x.Id })
            .HasDatabaseName("ix_reconciliation_runs_executed_at_id");
    }
}

internal sealed class DiscrepancyConfiguration : IEntityTypeConfiguration<Discrepancy>
{
    public void Configure(EntityTypeBuilder<Discrepancy> builder)
    {
        builder.ToTable("reconciliation_discrepancies");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => DiscrepancyId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.ReconciliationRunId)
            .HasColumnName("reconciliation_run_id")
            .HasConversion(id => id.Value, value => ReconciliationRunId.From(value))
            .IsRequired();

        builder.Property(x => x.Type)
            .HasColumnName("type")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.ProviderTransactionId)
            .HasColumnName("provider_transaction_id")
            .HasMaxLength(Discrepancy.MaxProviderTransactionIdLength)
            .IsRequired();

        builder.Property(x => x.PaymentIntentId)
            .HasColumnName("payment_intent_id");

        builder.Property(x => x.OperationType)
            .HasColumnName("operation_type")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.ComplexProperty(x => x.ExpectedLedgerAmount, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("expected_ledger_minor_units").IsRequired();
            money.Property(m => m.Currency)
                .HasColumnName("expected_ledger_currency_code")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.ComplexProperty(x => x.ProviderReportedAmount, money =>
        {
            money.Property(m => m.MinorUnits).HasColumnName("provider_reported_minor_units").IsRequired();
            money.Property(m => m.Currency)
                .HasColumnName("provider_reported_currency_code")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.DifferenceMinorUnits)
            .HasColumnName("difference_minor_units")
            .IsRequired();

        builder.Property(x => x.Description)
            .HasColumnName("description")
            .HasMaxLength(Discrepancy.MaxDescriptionLength)
            .IsRequired();

        builder.HasIndex(x => x.ReconciliationRunId)
            .HasDatabaseName("ix_reconciliation_discrepancies_run_id");
    }
}
