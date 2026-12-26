using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using Npgsql;

using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Commission;
using Orbit.Modules.Payments.Application.Disputes;
using Orbit.Modules.Payments.Application.Disputes.OpenChargeback;
using Orbit.Modules.Payments.Application.Disputes.SupportRefunds;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.PaymentIntents;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Application.PublicApi;
using Orbit.Modules.Payments.Application.Reconciliation;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.Commission;
using Orbit.Modules.Payments.Domain.Disputes;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Domain.Payouts;
using Orbit.Modules.Payments.Domain.Reconciliation;
using Orbit.Modules.Payments.Infrastructure.Commission;
using Orbit.Modules.Payments.Infrastructure.Disputes;
using Orbit.Modules.Payments.Infrastructure.Jobs;
using Orbit.Modules.Payments.Infrastructure.Ledger;
using Orbit.Modules.Payments.Infrastructure.Messaging;
using Orbit.Modules.Payments.Infrastructure.PaymentIntents;
using Orbit.Modules.Payments.Infrastructure.Payouts;
using Orbit.Modules.Payments.Infrastructure.Persistence;
using Orbit.Modules.Payments.Infrastructure.Providers;
using Orbit.Modules.Payments.Infrastructure.Reconciliation;

namespace Orbit.Modules.Payments.Infrastructure;

public static class PaymentsModule
{
    public const string ModuleName = "payments";
    public const string SchemaName = PaymentsDbContext.SchemaName;

    public static IServiceCollection AddPaymentsModule(
        this IServiceCollection services,
        string connectionString,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);

        if (configuration is not null)
        {
            services.Configure<PaymentsOptions>(configuration.GetSection(PaymentsOptions.SectionName));
            services.Configure<PayoutOptions>(configuration.GetSection(PayoutOptions.SectionName));
            services.Configure<PayoutBatchJobOptions>(configuration.GetSection(PayoutBatchJobOptions.SectionName));
            services.Configure<BankTransferOptions>(configuration.GetSection(BankTransferOptions.SectionName));
            services.Configure<ReconciliationOptions>(configuration.GetSection(ReconciliationOptions.SectionName));
            services.Configure<DisputeOptions>(configuration.GetSection(DisputeOptions.SectionName));
            services.Configure<CommissionOptions>(configuration.GetSection(CommissionOptions.SectionName));
        }
        else
        {
            services.AddOptions<PaymentsOptions>();
            services.AddOptions<PayoutOptions>();
            services.AddOptions<PayoutBatchJobOptions>();
            services.AddOptions<BankTransferOptions>();
            services.AddOptions<ReconciliationOptions>();
            services.AddOptions<DisputeOptions>();
            services.AddOptions<CommissionOptions>();
        }

        services.AddDbContext<PaymentsDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", PaymentsDbContext.SchemaName)));

        services.TryAddSingleton<IDbConnectionFactory>(_ =>
            new NpgsqlConnectionFactory(NpgsqlDataSource.Create(connectionString), ownsDataSources: true));

        services.AddScoped<PaymentsUnitOfWork>();
        services.AddScoped<IPaymentsUnitOfWork>(sp => sp.GetRequiredService<PaymentsUnitOfWork>());
        services.AddModuleUnitOfWork<IPaymentsUnitOfWork, IPaymentsUnitOfWork>();

        services.AddScoped<IPaymentIntentRepository, PaymentIntentRepository>();
        services.AddScoped<ILedgerAccountRepository, LedgerAccountRepository>();
        services.AddScoped<IJournalEntryRepository, JournalEntryRepository>();
        services.AddScoped<IBankAccountRepository, BankAccountRepository>();
        services.AddScoped<IVendorPayoutHoldRepository, VendorPayoutHoldRepository>();
        services.AddScoped<IPayoutBatchRepository, PayoutBatchRepository>();
        services.AddScoped<IReconciliationRunRepository, ReconciliationRunRepository>();
        services.AddScoped<IChargebackRepository, ChargebackRepository>();
        services.AddScoped<ISupportRefundRequestRepository, SupportRefundRequestRepository>();
        services.AddScoped<ICategoryCommissionRateRepository, CategoryCommissionRateRepository>();
        services.AddScoped<IVendorCommissionProfileRepository, VendorCommissionProfileRepository>();
        services.AddScoped<IProviderWebhookInbox, ProviderWebhookInbox>();
        services.AddScoped<PlatformLedgerAccountProvider>();
        services.AddScoped<IPlatformLedgerAccountProvider>(sp => sp.GetRequiredService<PlatformLedgerAccountProvider>());
        services.AddScoped<ISettlementLedgerAccountProvider>(sp => sp.GetRequiredService<PlatformLedgerAccountProvider>());
        services.AddScoped<IDisputeLedgerAccountProvider>(sp => sp.GetRequiredService<PlatformLedgerAccountProvider>());
        services.AddScoped<IPayoutLedgerAccountProvider>(sp => sp.GetRequiredService<PlatformLedgerAccountProvider>());
        services.AddScoped<IAdLedgerAccountProvider>(sp => sp.GetRequiredService<PlatformLedgerAccountProvider>());
        services.AddScoped<ILedgerReadRepository, DapperLedgerReadRepository>();
        services.AddScoped<IPayoutReadRepository, DapperPayoutReadRepository>();
        services.AddScoped<IPayoutBatchReadRepository, DapperPayoutBatchReadRepository>();
        services.AddScoped<IDisputeReadRepository, DapperDisputeReadRepository>();
        services.AddScoped<DapperReconciliationReadRepository>();
        services.AddScoped<IReconciliationLedgerReader>(sp => sp.GetRequiredService<DapperReconciliationReadRepository>());
        services.AddScoped<IReconciliationReadRepository>(sp => sp.GetRequiredService<DapperReconciliationReadRepository>());
        services.AddScoped<PaymentLedgerPoster>();
        services.AddScoped<SupportRefundExecutor>();
        services.AddScoped<Func<IRequestHandler<OpenChargebackCommand, Result<OpenChargebackResponse>>>>(sp =>
            () => sp.GetRequiredService<IRequestHandler<OpenChargebackCommand, Result<OpenChargebackResponse>>>());
        services.AddScoped<IPaymentsApi, PaymentsApi>();
        services.AddSingleton<ReconciliationJob>();
        services.AddSingleton<BuildPayoutBatchJob>();

        services.AddSingleton<IProviderWebhookVerifier, ProviderWebhookVerifier>();
        services.AddHttpClient<IPaymentProviderGateway, PaymentProviderGateway>((sp, client) =>
        {
            PaymentsOptions cfg = sp.GetRequiredService<IOptions<PaymentsOptions>>().Value;
            if (cfg.RequestTimeout > TimeSpan.Zero)
            {
                client.Timeout = cfg.RequestTimeout;
            }
        });
        services.AddHttpClient<BankTransferGateway>((sp, client) =>
        {
            BankTransferOptions cfg = sp.GetRequiredService<IOptions<BankTransferOptions>>().Value;
            if (cfg.RequestTimeout > TimeSpan.Zero)
            {
                client.Timeout = cfg.RequestTimeout;
            }
        });
        services.TryAddScoped<IBankTransferGateway>(sp =>
            sp.GetRequiredService<BankTransferGateway>());
        services.AddHttpClient<PaymobSettlementReportClient>((sp, client) =>
        {
            PaymentsOptions cfg = sp.GetRequiredService<IOptions<PaymentsOptions>>().Value;
            if (cfg.RequestTimeout > TimeSpan.Zero)
            {
                client.Timeout = cfg.RequestTimeout;
            }
        });
        services.TryAddScoped<IProviderSettlementReportClient>(sp =>
            sp.GetRequiredService<PaymobSettlementReportClient>());

        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing
                .AddSource(PaymentsProviderTelemetry.SourceName)
                .AddSource(PaymentsApplicationTelemetry.SourceName))
            .WithMetrics(metrics => metrics
                .AddMeter(PaymentsProviderTelemetry.SourceName)
                .AddMeter(PaymentsApplicationTelemetry.SourceName));

        services.AddPaymentsConsumers();

        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IPaymentsUnitOfWork>());

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterPaymentsIntegrationEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<PaymentAuthorizedIntegrationEvent>(PaymentsEventTypes.PaymentAuthorized, version: 1);
        registry.Register<PaymentFailedIntegrationEvent>(PaymentsEventTypes.PaymentFailed, version: 1);
        registry.Register<PaymentCapturedIntegrationEvent>(PaymentsEventTypes.PaymentCaptured, version: 1);
        registry.Register<PaymentVoidedIntegrationEvent>(PaymentsEventTypes.PaymentVoided, version: 1);
        registry.Register<RefundIssuedIntegrationEvent>(PaymentsEventTypes.RefundIssued, version: 1);
        registry.Register<EscrowReleasedIntegrationEvent>(PaymentsEventTypes.EscrowReleased, version: 1);
        registry.Register<CommissionChargedIntegrationEvent>(PaymentsEventTypes.CommissionCharged, version: 1);
        registry.Register<VendorBalanceCreditedIntegrationEvent>(PaymentsEventTypes.VendorBalanceCredited, version: 1);
        registry.Register<LedgerReversalPostedIntegrationEvent>(PaymentsEventTypes.LedgerReversalPosted, version: 1);
        registry.Register<ReconciliationDiscrepancyFoundIntegrationEvent>(PaymentsEventTypes.ReconciliationDiscrepancyFound, version: 1);
        registry.Register<ChargebackOpenedIntegrationEvent>(PaymentsEventTypes.ChargebackOpened, version: 1);
        registry.Register<PayoutBatchBuiltIntegrationEvent>(PaymentsEventTypes.PayoutBatchBuilt, version: 1);
        registry.Register<PayoutBatchApprovedIntegrationEvent>(PaymentsEventTypes.PayoutBatchApproved, version: 1);
        registry.Register<PayoutSentIntegrationEvent>(PaymentsEventTypes.PayoutSent, version: 1);
        registry.Register<PayoutFailedIntegrationEvent>(PaymentsEventTypes.PayoutFailed, version: 1);
        registry.Register<AdTopUpPaidIntegrationEvent>(PaymentsEventTypes.AdTopUpPaid, version: 1);
        registry.RegisterPaymentsConsumedEvents();

        return registry;
    }
}
