using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.UserProfiles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Infrastructure.Keycloak;
using Orbit.Modules.Identity.Infrastructure.Persistence;
using Orbit.Modules.Identity.Infrastructure.UserProfiles;

namespace Orbit.Modules.Identity.Infrastructure;

public static class IdentityModule
{
    public const string ModuleName = "identity";
    public const string SchemaName = IdentityDbContext.SchemaName;

    public static IServiceCollection AddIdentityModule(
        this IServiceCollection services,
        string connectionString,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);

        services.AddDbContext<IdentityDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", IdentityDbContext.SchemaName)));

        services.TryAddSingleton<IDbConnectionFactory>(_ =>
            new NpgsqlConnectionFactory(NpgsqlDataSource.Create(connectionString), ownsDataSources: true));

        services.AddScoped<IdentityUnitOfWork>();
        services.AddScoped<IIdentityUnitOfWork>(sp => sp.GetRequiredService<IdentityUnitOfWork>());
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<IdentityUnitOfWork>());

        services.AddScoped<IUserProfileRepository, UserProfileRepository>();
        services.AddScoped<IUserProfileReadRepository, DapperUserProfileReadRepository>();
        services.AddScoped<IIdentityOutbox, IdentityOutbox>();
        services.AddScoped<IIdentityInbox, IdentityInbox>();

        if (configuration is not null)
        {
            services.Configure<KeycloakOptions>(configuration.GetSection(KeycloakOptions.SectionName));
        }
        else
        {
            services.AddOptions<KeycloakOptions>();
        }

        services.AddScoped<IKeycloakWebhookValidator, KeycloakWebhookValidator>();
        services.AddSingleton<IKeycloakEventMapper, KeycloakEventMapper>();
        services.AddHttpClient<IKeycloakUserProvisioner, KeycloakAdminClient>();

        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<IIdentityUnitOfWork>());

        return services;
    }

    public static IntegrationEventTypeRegistry RegisterIdentityIntegrationEvents(
        this IntegrationEventTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register<UserRegisteredIntegrationEvent>(IdentityEventTypes.UserRegistered, version: 1);
        registry.Register<EmailVerifiedIntegrationEvent>(IdentityEventTypes.EmailVerified, version: 1);

        return registry;
    }
}
