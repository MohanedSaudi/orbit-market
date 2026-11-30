using Orbit.BuildingBlocks.Infrastructure.Observability;
using Orbit.ServiceDefaults;

namespace Orbit.Bff.Observability;

/// <summary>Host assembly marker for integration and smoke test factories.</summary>
public sealed class BffHostMarker;

/// <summary>Observability and Redis readiness check registration for <c>Orbit.Bff</c>.</summary>
public static class BffObservabilityExtensions
{
    public static WebApplicationBuilder AddBffObservability(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddServiceDefaults(options =>
        {
            options.ServiceName = BffTelemetry.ServiceName;
            options.EnableAspNetCoreInstrumentation = true;
            options.EnableHttpClientInstrumentation = true;
            options.EnableNpgsqlInstrumentation = false;
        });

        IHealthChecksBuilder healthChecks = builder.Services.AddHealthChecks();

        string? redisConn = builder.Configuration.GetConnectionString("redis");
        if (!string.IsNullOrWhiteSpace(redisConn))
        {
            healthChecks.AddOrbitRedisHealthCheck(redisConn, name: "redis");
        }

        return builder;
    }

    public static WebApplication UseBffObservability(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseOrbitObservability();
        return app;
    }
}
