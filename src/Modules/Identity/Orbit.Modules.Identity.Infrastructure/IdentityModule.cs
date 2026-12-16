using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.Impersonation;
using Orbit.Modules.Identity.Application.PublicApi;
using Orbit.Modules.Identity.Application.Sessions;
using Orbit.Modules.Identity.Application.UserProfiles;
using Orbit.Modules.Identity.Application.UserProfiles.AnonymizeUser;
using Orbit.Modules.Identity.Application.UserProfiles.RequestAccountDeletion;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Infrastructure.Jobs;
using Orbit.Modules.Identity.Infrastructure.Keycloak;
using Orbit.Modules.Identity.Infrastructure.Messaging;
using Orbit.Modules.Identity.Infrastructure.Persistence;
using Orbit.Modules.Identity.Infrastructure.Redis;
using Orbit.Modules.Identity.Infrastructure.Roles;
using Orbit.Modules.Identity.Infrastructure.Security;
using Orbit.Modules.Identity.Infrastructure.Sessions;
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
        services.AddModuleUnitOfWork<IIdentityUnitOfWork, IIdentityUnitOfWork>();
        services.AddScoped<IIdentityApi, IdentityApi>();

        services.AddScoped<IUserProfileRepository, UserProfileRepository>();
        services.AddScoped<IUserProfileReadRepository, DapperUserProfileReadRepository>();
        services.AddScoped<IRoleAssignmentRepository, RoleAssignmentRepository>();
        services.AddScoped<IRoleAssignmentReadRepository, DapperRoleAssignmentReadRepository>();
        services.AddScoped<IUserSessionRepository, UserSessionRepository>();
        services.AddScoped<ISessionReadRepository, DapperSessionReadRepository>();
        services.AddScoped<ISecurityIncidentRepository, SecurityIncidentRepository>();
        services.AddScoped<ISecurityEventReadRepository, DapperSecurityEventReadRepository>();
        services.AddScoped<IIdentityOutbox, IdentityOutbox>();
        services.AddScoped<IIdentityInbox, IdentityInbox>();
        services.AddScoped<IAnonymizeUsersSqlSession, EfCoreAnonymizeUsersSqlSession>();
        services.AddScoped<IAnonymizeUsersBatchClaimer, PostgresAnonymizeUsersBatchClaimer>();
        services.TryAddSingleton(new AnonymizeUsersOptions());
        services.AddTransient<AnonymizeUsersJob>();
        services.TryAddSingleton<INotBeforeStore, NotBeforeStore>();
        services.TryAddSingleton<ISessionRevocationStore, SessionRevocationStore>();

        if (configuration is not null)
        {
            services.Configure<KeycloakOptions>(configuration.GetSection(KeycloakOptions.SectionName));
            services.Configure<SessionRevocationOptions>(configuration.GetSection(SessionRevocationOptions.SectionName));
            services.Configure<AccountDeletionOptions>(configuration.GetSection(AccountDeletionOptions.SectionName));
            services.Configure<ImpersonationOptions>(configuration.GetSection(ImpersonationOptions.SectionName));
        }
        else
        {
            services.AddOptions<KeycloakOptions>();
            services.AddOptions<SessionRevocationOptions>();
            services.AddOptions<AccountDeletionOptions>();
            services.AddOptions<ImpersonationOptions>();
        }

        services.AddHttpClient(BackChannelLogoutTokenValidator.HttpClientName);
        services.AddSingleton<IBackChannelLogoutTokenValidator, BackChannelLogoutTokenValidator>();
        services.AddScoped<IKeycloakWebhookValidator, KeycloakWebhookValidator>();
        services.AddSingleton<IKeycloakEventMapper, KeycloakEventMapper>();
        services.AddSingleton<KeycloakAdminTokenCache>();
        services.AddTransient<KeycloakResilienceHandler>();
        services.AddHttpClient<KeycloakAdminClient>()
            .AddHttpMessageHandler<KeycloakResilienceHandler>();
        services.AddTransient<IKeycloakUserProvisioner>(sp => sp.GetRequiredService<KeycloakAdminClient>());
        services.AddTransient<IKeycloakRoleSynchronizer, KeycloakRoleSynchronizer>();
        services.AddTransient<IKeycloakSessionClient, KeycloakSessionClient>();

        services.AddIdentityConsumers();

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
        registry.Register<UserDeletionRequestedIntegrationEvent>(IdentityEventTypes.UserDeletionRequested, version: 1);
        registry.Register<UserAnonymizedIntegrationEvent>(IdentityEventTypes.UserAnonymized, version: 1);
        registry.Register<UserSuspendedIntegrationEvent>(IdentityEventTypes.UserSuspended, version: 1);
        registry.Register<SessionRevokedIntegrationEvent>(IdentityEventTypes.SessionRevoked, version: 1);
        registry.Register<SecurityIncidentRaisedIntegrationEvent>(IdentityEventTypes.SecurityIncidentRaised, version: 1);
        registry.Register<PasswordChangedIntegrationEvent>(IdentityEventTypes.PasswordChanged, version: 1);
        registry.Register<MfaEnrolledIntegrationEvent>(IdentityEventTypes.MfaEnrolled, version: 1);
        registry.Register<AccountLockedIntegrationEvent>(IdentityEventTypes.AccountLocked, version: 1);
        registry.RegisterIdentityConsumedEvents();

        return registry;
    }
}
