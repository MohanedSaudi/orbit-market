using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Domain.Commission;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Domain.Reconciliation;
using Orbit.Modules.Payments.Infrastructure.Messaging;

namespace Orbit.Modules.Payments.Infrastructure.Persistence;

internal sealed class PaymentsDbContext(
    DbContextOptions<PaymentsDbContext> options,
    TimeProvider timeProvider,
    IOutboxContext? outboxContext = null,
    ILogger<PaymentsDbContext>? logger = null,
    IOutboxEventMapper? outboxEventMapper = null)
    : ModuleDbContextBase(options, timeProvider, outboxContext, logger, outboxEventMapper ?? new PaymentsOutboxEventMapper())
{
    public const string SchemaName = "payments";

    public override string Schema => SchemaName;

    public DbSet<PaymentIntent> PaymentIntents => Set<PaymentIntent>();

    public DbSet<LedgerAccount> LedgerAccounts => Set<LedgerAccount>();

    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();

    public DbSet<JournalLine> JournalLines => Set<JournalLine>();

    public DbSet<BankAccount> VendorBankAccounts => Set<BankAccount>();

    public DbSet<VendorPayoutHold> VendorPayoutHolds => Set<VendorPayoutHold>();

    public DbSet<PayoutBatch> PayoutBatches => Set<PayoutBatch>();

    public DbSet<PayoutLine> PayoutLines => Set<PayoutLine>();

    public DbSet<ReconciliationRun> ReconciliationRuns => Set<ReconciliationRun>();

    public DbSet<Discrepancy> ReconciliationDiscrepancies => Set<Discrepancy>();

    public DbSet<Chargeback> Chargebacks => Set<Chargeback>();

    public DbSet<Evidence> ChargebackEvidences => Set<Evidence>();

    public DbSet<SupportRefundRequest> SupportRefundRequests => Set<SupportRefundRequest>();

    public DbSet<SupportRefundAuditEntry> SupportRefundAuditEntries => Set<SupportRefundAuditEntry>();

    public DbSet<CategoryCommissionRate> CategoryCommissionRates => Set<CategoryCommissionRate>();

    public DbSet<VendorCommissionProfile> VendorCommissionProfiles => Set<VendorCommissionProfile>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PaymentsDbContext).Assembly);
    }
}
