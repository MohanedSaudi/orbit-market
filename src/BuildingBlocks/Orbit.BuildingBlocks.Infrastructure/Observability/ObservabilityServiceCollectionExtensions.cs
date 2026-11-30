using System.Diagnostics;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Npgsql;

using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

using Orbit.BuildingBlocks.Infrastructure.Persistence;

using Serilog;
using Serilog.Events;

using MsLogger = Microsoft.Extensions.Logging.ILogger;

namespace Orbit.BuildingBlocks.Infrastructure.Observability;

/// <summary>
/// Shared OpenTelemetry, Serilog (JSON + CorrelationId + PII redaction), RED metrics,
/// and liveness/readiness health check registration across Orbit hosts.
/// </summary>
public static class ObservabilityServiceCollectionExtensions
{
    public const string LiveHealthPath = "/health/live";
    public const string ReadyHealthPath = "/health/ready";
    private const string LegacyLivePath = "/alive";
    private const string LegacyHealthPath = "/health";

    public static TBuilder AddOrbitObservability<TBuilder>(
        this TBuilder builder,
        Action<OrbitObservabilityOptions>? configure = null)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        OrbitObservabilityOptions options = new()
        {
            ServiceName = builder.Environment.ApplicationName
        };
        builder.Configuration.GetSection(OrbitObservabilityOptions.SectionName).Bind(options);
        configure?.Invoke(options);

        string? otlpEndpoint = !string.IsNullOrWhiteSpace(options.OtlpEndpoint)
            ? options.OtlpEndpoint
            : builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton(options);
        builder.Services.TryAddSingleton<OrbitRequestObservabilityMiddleware>();
        builder.Services.TryAddTransient<CorrelationIdDelegatingHandler>();
        builder.Services.TryAddScoped<IOutboxContext, AmbientOutboxContext>();

        builder.Services.ConfigureHttpClientDefaults(http =>
            http.AddHttpMessageHandler<CorrelationIdDelegatingHandler>());

        ConfigureSerilog(builder, options, otlpEndpoint);
        ConfigureOpenTelemetry(builder, options, otlpEndpoint);

        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);

        return builder;
    }

    public static IApplicationBuilder UseOrbitObservability(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<OrbitRequestObservabilityMiddleware>();
    }

    public static IEndpointRouteBuilder MapOrbitHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        HealthCheckOptions liveOptions = new()
        {
            Predicate = r => r.Tags.Contains("live"),
            ResponseWriter = (ctx, report) => WriteSanitizedHealthResponseAsync(ctx, report, ctx.RequestAborted)
        };

        HealthCheckOptions readyOptions = new()
        {
            Predicate = r => r.Tags.Contains("ready"),
            ResponseWriter = (ctx, report) => WriteSanitizedHealthResponseAsync(ctx, report, ctx.RequestAborted)
        };

        endpoints.MapHealthChecks(LiveHealthPath, liveOptions).AllowAnonymous();
        endpoints.MapHealthChecks(ReadyHealthPath, readyOptions).AllowAnonymous();

        IHostEnvironment? environment = endpoints.ServiceProvider.GetService<IHostEnvironment>();
        if (environment?.IsDevelopment() == true)
        {
            endpoints.MapHealthChecks(LegacyLivePath, liveOptions).AllowAnonymous();
            endpoints.MapHealthChecks(LegacyHealthPath, new HealthCheckOptions
            {
                ResponseWriter = (ctx, report) => WriteSanitizedHealthResponseAsync(ctx, report, ctx.RequestAborted)
            }).AllowAnonymous();
        }

        return endpoints;
    }

    private static void ConfigureSerilog<TBuilder>(
        TBuilder builder,
        OrbitObservabilityOptions options,
        string? otlpEndpoint)
        where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddSerilog((services, loggerConfig) =>
        {
            loggerConfig
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(services)
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("ServiceName", options.ServiceName)
                .Enrich.With<CorrelationIdEnricher>()
                .Enrich.With<PiiRedactingEnricher>()
                .Destructure.With<PiiRedactingDestructuringPolicy>();

            if (options.EnableConsoleJsonLogging)
            {
                loggerConfig.WriteTo.Console(new RedactingCompactJsonFormatter());
            }

            if (!string.IsNullOrWhiteSpace(otlpEndpoint))
            {
                loggerConfig.WriteTo.OpenTelemetry(sinkOptions =>
                {
                    sinkOptions.Endpoint = otlpEndpoint;
                    sinkOptions.ResourceAttributes = new Dictionary<string, object>
                    {
                        ["service.name"] = options.ServiceName
                    };
                });
            }
        });
    }

    private static void ConfigureOpenTelemetry<TBuilder>(
        TBuilder builder,
        OrbitObservabilityOptions options,
        string? otlpEndpoint)
        where TBuilder : IHostApplicationBuilder
    {
        bool hasOtlp = !string.IsNullOrWhiteSpace(otlpEndpoint);

        builder.Logging.Configure(loggingOptions =>
        {
            loggingOptions.ActivityTrackingOptions =
                ActivityTrackingOptions.TraceId |
                ActivityTrackingOptions.SpanId |
                ActivityTrackingOptions.ParentId;
        });

        var otelBuilder = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource =>
                resource.AddService(
                    serviceName: options.ServiceName,
                    serviceVersion: options.ServiceVersion));

        otelBuilder.WithTracing(tracing =>
        {
            tracing.AddSource(OrbitObservabilityTelemetry.AllActivitySourceNames);
            if (options.AdditionalActivitySources.Length > 0)
            {
                tracing.AddSource(options.AdditionalActivitySources);
            }

            if (options.EnableAspNetCoreInstrumentation)
            {
                tracing.AddAspNetCoreInstrumentation(aspNetCore =>
                {
                    aspNetCore.RecordException = true;
                    aspNetCore.Filter = static httpContext =>
                        !httpContext.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase) &&
                        !httpContext.Request.Path.StartsWithSegments(LegacyLivePath, StringComparison.OrdinalIgnoreCase);
                });
            }

            if (options.EnableHttpClientInstrumentation)
            {
                tracing.AddHttpClientInstrumentation(httpClient =>
                {
                    httpClient.RecordException = true;
                });
            }

            if (options.EnableNpgsqlInstrumentation)
            {
                tracing.AddNpgsql();
            }

            if (hasOtlp)
            {
                tracing.AddOtlpExporter();
            }
        });

        otelBuilder.WithMetrics(metrics =>
        {
            metrics.AddMeter(OrbitObservabilityTelemetry.AllMeterNames);
            if (options.AdditionalMeters.Length > 0)
            {
                metrics.AddMeter(options.AdditionalMeters);
            }

            if (options.EnableAspNetCoreInstrumentation)
            {
                metrics.AddAspNetCoreInstrumentation();
            }

            if (options.EnableHttpClientInstrumentation)
            {
                metrics.AddHttpClientInstrumentation();
            }

            if (options.EnableRuntimeInstrumentation)
            {
                metrics.AddRuntimeInstrumentation();
            }

            if (hasOtlp)
            {
                metrics.AddOtlpExporter();
            }
        });
    }

    private static Task WriteSanitizedHealthResponseAsync(
        HttpContext context,
        HealthReport report,
        CancellationToken cancellationToken)
    {
        context.Response.ContentType = "application/json";

        var payload = new
        {
            status = report.Status.ToString(),
            totalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 2),
            checks = report.Entries.Select(entry => new
            {
                name = entry.Key,
                status = entry.Value.Status.ToString(),
                durationMs = Math.Round(entry.Value.Duration.TotalMilliseconds, 2),
            })
        };

        return context.Response.WriteAsync(
            JsonSerializer.Serialize(payload),
            cancellationToken);
    }
}

/// <summary>
/// Propagates <c>X-Correlation-Id</c>, records HTTP RED metrics (<c>orbit.http.*</c>),
/// and logs sanitized request completion metadata without PII.
/// </summary>
internal sealed class OrbitRequestObservabilityMiddleware(
    TimeProvider timeProvider,
    ILogger<OrbitRequestObservabilityMiddleware> logger) : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        string correlationId = ResolveCorrelationId(context);
        context.Request.Headers[OrbitCorrelationContext.HeaderName] = correlationId;
        context.Response.OnStarting(static state =>
        {
            (HttpContext httpContext, string id) = ((HttpContext, string))state;
            httpContext.Response.Headers[OrbitCorrelationContext.HeaderName] = id;
            return Task.CompletedTask;
        }, (context, correlationId));

        using IDisposable correlationScope = OrbitCorrelationContext.BeginScope(correlationId);
        long startTimestamp = timeProvider.GetTimestamp();
        bool faulted = false;

        try
        {
            await next(context);
        }
        catch (Exception)
        {
            faulted = true;
            throw;
        }
        finally
        {
            double elapsedMs = timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds;
            int statusCode = faulted && context.Response.StatusCode < StatusCodes.Status500InternalServerError
                ? StatusCodes.Status500InternalServerError
                : context.Response.StatusCode;

            string route = context.GetEndpoint() is RouteEndpoint routeEndpoint
                ? routeEndpoint.RoutePattern.RawText ?? context.Request.Path.Value ?? "/"
                : context.Request.Path.Value ?? "/";

            TagList tags = new()
            {
                { "http.request.method", context.Request.Method },
                { "http.route", route },
                { "http.response.status_code", statusCode },
            };

            OrbitObservabilityTelemetry.HttpRequests.Add(1, tags);
            OrbitObservabilityTelemetry.HttpRequestDurationMs.Record(elapsedMs, tags);

            if (faulted || statusCode >= StatusCodes.Status500InternalServerError)
            {
                OrbitObservabilityTelemetry.HttpErrors.Add(1, tags);
            }

            if (context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase) ||
                context.Request.Path.StartsWithSegments("/alive", StringComparison.OrdinalIgnoreCase))
            {
                ObservabilityLog.HealthRequestCompleted(logger, context.Request.Method, route, statusCode, elapsedMs);
            }
            else
            {
                ObservabilityLog.HttpRequestCompleted(logger, context.Request.Method, route, statusCode, elapsedMs);
            }
        }
    }

    private static string ResolveCorrelationId(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue(OrbitCorrelationContext.HeaderName, out Microsoft.Extensions.Primitives.StringValues values))
        {
            string? candidate = values.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        if (Activity.Current is { TraceId: var traceId } && traceId != default)
        {
            return traceId.ToHexString();
        }

        return Guid.CreateVersion7().ToString("N");
    }
}

internal static partial class ObservabilityLog
{
    [LoggerMessage(
        EventId = 9001,
        Level = LogLevel.Information,
        Message = "HTTP {Method} {Route} responded {StatusCode} in {ElapsedMs:F1} ms")]
    public static partial void HttpRequestCompleted(
        MsLogger logger,
        string method,
        string route,
        int statusCode,
        double elapsedMs);

    [LoggerMessage(
        EventId = 9002,
        Level = LogLevel.Debug,
        Message = "Health probe {Method} {Route} responded {StatusCode} in {ElapsedMs:F1} ms")]
    public static partial void HealthRequestCompleted(
        MsLogger logger,
        string method,
        string route,
        int statusCode,
        double elapsedMs);
}
