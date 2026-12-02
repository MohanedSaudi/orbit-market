using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.PublicApi;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;
using Orbit.Modules.Payments.Infrastructure.Ledger;
using Orbit.Modules.Payments.Infrastructure.PaymentIntents;
using Orbit.Modules.Payments.Infrastructure.Persistence;

namespace Orbit.Modules.Payments.Infrastructure;

public static class PaymentsModule
{
    public const string ModuleName = "payments";
    public const string SchemaName = PaymentsDbContext.SchemaName;

    public static IServiceCollection AddPaymentsModule(
        this IServiceCollection services,
        string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);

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
        services.AddScoped<IPaymentsApi, PaymentsApi>();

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

        return registry;
    }
}
