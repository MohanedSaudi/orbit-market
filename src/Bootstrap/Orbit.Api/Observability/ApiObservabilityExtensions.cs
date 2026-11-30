using Orbit.BuildingBlocks.Infrastructure.Observability;
using Orbit.ServiceDefaults;

namespace Orbit.Api.Observability;

/// <summary>Host assembly marker for integration and smoke test factories.</summary>
public sealed class ApiHostMarker;

/// <summary>Observability and dependency health check registration for <c>Orbit.Api</c>.</summary>
public static class ApiObservabilityExtensions
{
    public static WebApplicationBuilder AddApiObservability(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddServiceDefaults(options =>
        {
            options.ServiceName = "Orbit.Api";
            options.EnableAspNetCoreInstrumentation = true;
            options.EnableHttpClientInstrumentation = true;
            options.EnableNpgsqlInstrumentation = true;
        });

        IHealthChecksBuilder healthChecks = builder.Services.AddHealthChecks();

        string? orbitConn = builder.Configuration.GetConnectionString("orbit");
        if (!string.IsNullOrWhiteSpace(orbitConn))
        {
            healthChecks.AddOrbitPostgresHealthCheck(orbitConn, name: "postgres");
        }

        string? rabbitConn = builder.Configuration.GetConnectionString("rabbitmq");
        if (!string.IsNullOrWhiteSpace(rabbitConn))
        {
            healthChecks.AddOrbitRabbitMqHealthCheck(rabbitConn, name: "rabbitmq");
        }

        string? redisConn = builder.Configuration.GetConnectionString("redis");
        if (!string.IsNullOrWhiteSpace(redisConn))
        {
            healthChecks.AddOrbitRedisHealthCheck(redisConn, name: "redis");
        }

        return builder;
    }

    public static WebApplication UseApiObservability(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseOrbitObservability();
        return app;
    }
}
