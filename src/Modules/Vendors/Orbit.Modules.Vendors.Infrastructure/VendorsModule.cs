using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Application.PublicApi;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Infrastructure.Applications;
using Orbit.Modules.Vendors.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Infrastructure.Stores;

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
        }
        else
        {
            services.AddOptions<VendorsCacheOptions>();
        }

        services.AddSingleton<IStoreActiveCache, InMemoryStoreActiveCache>();
        services.AddScoped<IVendorsApi, VendorsApi>();

        services.AddScoped<IVendorApplicationRepository, VendorApplicationRepository>();
        services.AddScoped<IVendorApplicationReadRepository, DapperVendorApplicationReadRepository>();
        services.AddScoped<IStoreRepository, StoreRepository>();
        services.AddScoped<IStoreReadRepository, DapperStoreReadRepository>();
        services.AddScoped<IVendorsOutbox, VendorsOutbox>();

        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IVendorsUnitOfWork>());

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterVendorsIntegrationEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<VendorApplicationSubmittedIntegrationEvent>(VendorEventTypes.VendorApplicationSubmitted, version: 1);
        registry.Register<VendorApprovedIntegrationEvent>(VendorEventTypes.VendorApproved, version: 1);
        registry.Register<VendorRejectedIntegrationEvent>(VendorEventTypes.VendorRejected, version: 1);
        registry.Register<VendorSuspendedIntegrationEvent>(VendorEventTypes.VendorSuspended, version: 1);
        registry.Register<VendorReinstatedIntegrationEvent>(VendorEventTypes.VendorReinstated, version: 1);
        registry.Register<VendorProfileChangedIntegrationEvent>(VendorEventTypes.VendorProfileChanged, version: 1);
        registry.Register<StaffInvitedIntegrationEvent>(VendorEventTypes.StaffInvited, version: 1);

        return registry;
    }
}
