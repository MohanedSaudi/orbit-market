using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Infrastructure.Persistence;

namespace Orbit.Modules.Identity.Infrastructure;

public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(
        this IServiceCollection services,
        string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContext<IdentityDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", IdentityDbContext.SchemaName)));

        services.AddModuleUnitOfWork<IdentityDbContext>();
        services.AddScoped<IIdentityUnitOfWork, IdentityUnitOfWork>();

        return services;
    }
}
