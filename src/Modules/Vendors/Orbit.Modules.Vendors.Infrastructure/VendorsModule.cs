using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Application.Plans;
using Orbit.Modules.Vendors.Application.PublicApi;
using Orbit.Modules.Vendors.Application.Tiers;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Plans;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Domain.Tiers;
using Orbit.Modules.Vendors.Infrastructure.Applications;
using Orbit.Modules.Vendors.Infrastructure.Jobs;
using Orbit.Modules.Vendors.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Infrastructure.Stores;
using Orbit.Modules.Vendors.Infrastructure.Tiers;

namespace Orbit.Modules.Vendors.Infrastructure;

public static class VendorsModule
{
    public const string ModuleName = "vendors";
    public const string SchemaName = VendorsDbContext.SchemaName;

    public static IServiceCollection AddVendorsModule(
        this IServiceCollection services,
        string connectionString,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);

        services.AddDbContext<VendorsDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", VendorsDbContext.SchemaName)));

        services.TryAddSingleton<IDbConnectionFactory>(_ =>
            new NpgsqlConnectionFactory(NpgsqlDataSource.Create(connectionString), ownsDataSources: true));

        services.AddScoped<VendorsUnitOfWork>();
        services.AddScoped<IVendorsUnitOfWork>(sp => sp.GetRequiredService<VendorsUnitOfWork>());
        services.AddModuleUnitOfWork<IVendorsUnitOfWork, IVendorsUnitOfWork>();

        if (configuration is not null)
        {
            services.Configure<VendorsCacheOptions>(configuration.GetSection(VendorsCacheOptions.SectionName));
            services.Configure<VendorsPlanOptions>(configuration.GetSection(VendorsPlanOptions.SectionName));
        }
        else
        {
            services.AddOptions<VendorsCacheOptions>();
            services.AddOptions<VendorsPlanOptions>();
        }

        services.AddSingleton<IStoreActiveCache, InMemoryStoreActiveCache>();
        services.AddScoped<IVendorsApi, VendorsApi>();

        services.AddScoped<IVendorApplicationRepository, VendorApplicationRepository>();
        services.AddScoped<IVendorApplicationReadRepository, DapperVendorApplicationReadRepository>();
        services.AddScoped<IStoreRepository, StoreRepository>();
        services.AddScoped<IStoreReadRepository, DapperStoreReadRepository>();
        services.AddScoped<IVendorMetricsRepository, VendorMetricsRepository>();
        services.AddScoped<IVendorTierPlanReadRepository, DapperVendorTierPlanReadRepository>();
        services.AddScoped<IPlanSubscriptionRepository, PlanSubscriptionRepository>();
        services.AddScoped<IVendorMetricEventStore, VendorMetricEventStore>();
        services.AddScoped<IVendorsOutbox, VendorsOutbox>();

        services.TryAddSingleton(new RecalculateTiersOptions());
        services.TryAddTransient<RecalculateTiersJob>();

        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IVendorsUnitOfWork>());

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterVendorsIntegrationEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        RegisterIfAbsent<VendorApplicationSubmittedIntegrationEvent>(registry, VendorEventTypes.VendorApplicationSubmitted, version: 1);
        RegisterIfAbsent<VendorApprovedIntegrationEvent>(registry, VendorEventTypes.VendorApproved, version: 1);
        RegisterIfAbsent<VendorRejectedIntegrationEvent>(registry, VendorEventTypes.VendorRejected, version: 1);
        RegisterIfAbsent<VendorSuspendedIntegrationEvent>(registry, VendorEventTypes.VendorSuspended, version: 1);
        RegisterIfAbsent<VendorReinstatedIntegrationEvent>(registry, VendorEventTypes.VendorReinstated, version: 1);
        RegisterIfAbsent<VendorProfileChangedIntegrationEvent>(registry, VendorEventTypes.VendorProfileChanged, version: 1);
        RegisterIfAbsent<StaffInvitedIntegrationEvent>(registry, VendorEventTypes.StaffInvited, version: 1);
        RegisterIfAbsent<VendorTierChangedIntegrationEvent>(registry, VendorEventTypes.VendorTierChanged, version: 1);
        RegisterIfAbsent<VendorTierDowngradeWarningIntegrationEvent>(registry, VendorEventTypes.VendorTierDowngradeWarning, version: 1);
        RegisterIfAbsent<VendorPlanChangedIntegrationEvent>(registry, VendorEventTypes.VendorPlanChanged, version: 1);

        return registry;
    }

    internal static void RegisterIfAbsent<TEvent>(
        IntegrationEventTypeRegistry registry,
        string eventType,
        int version)
        where TEvent : class
    {
        if (registry.TryResolve(eventType, version, out _))
        {
            return;
        }

        registry.Register<TEvent>(eventType, version);
    }
}
