using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Orbit.BuildingBlocks.Application.Exceptions;
using Orbit.BuildingBlocks.Application.Transactions;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    /// <summary>Registers shared persistence services (concurrency error mapper and default <see cref="TimeProvider"/>).</summary>
    public static IServiceCollection AddOrbitPersistence(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IExceptionErrorMapper, ConcurrencyExceptionErrorMapper>();

        return services;
    }

    /// <summary>Registers a module's <see cref="IUnitOfWork"/> backed by its <see cref="ModuleDbContextBase"/>.</summary>
    public static IServiceCollection AddModuleUnitOfWork<TDbContext>(this IServiceCollection services)
        where TDbContext : ModuleDbContextBase
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IUnitOfWork, EfUnitOfWork<TDbContext>>();
        return services;
    }
}
