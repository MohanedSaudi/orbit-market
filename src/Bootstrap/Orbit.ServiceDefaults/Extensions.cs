using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

using Orbit.BuildingBlocks.Infrastructure.Observability;

namespace Orbit.ServiceDefaults;

/// <summary>
/// Shared service defaults for Orbit host projects delegating observability and health checks
/// to <see cref="ObservabilityServiceCollectionExtensions"/>.
/// </summary>
public static class Extensions
{
    public static TBuilder AddServiceDefaults<TBuilder>(
        this TBuilder builder,
        Action<OrbitObservabilityOptions>? configureObservability = null)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddOrbitObservability(configureObservability);
        return builder;
    }

    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapOrbitHealthChecks();
        return app;
    }
}
