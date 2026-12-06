using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Reporting.Contracts;
using Orbit.Modules.Reporting.Persistence;
using Orbit.Modules.Reporting.Projections;

namespace Orbit.Modules.Reporting;

internal sealed class ReportingApi : IReportingApi;

public static class ReportingModule
{
    public const string ModuleName = "reporting";
    public const string SchemaName = ReportingDbContext.SchemaName;

    public static IServiceCollection AddReportingModule(
        this IServiceCollection services,
        string connectionString,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _ = configuration;

        services.TryAddSingleton(TimeProvider.System);

        services.AddDbContext<ReportingDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", ReportingDbContext.SchemaName)));

        services.TryAddSingleton<IDbConnectionFactory>(_ =>
            new NpgsqlConnectionFactory(NpgsqlDataSource.Create(connectionString), ownsDataSources: true));

        services.AddScoped<DailyVendorSalesProjection>();
        services.AddScoped<FunnelProjection>();
        services.AddScoped<GmvProjection>();
        services.AddScoped<TakeRateProjection>();
        services.AddScoped<IReportingApi, ReportingApi>();

        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddSource(ReportingTelemetry.SourceName))
            .WithMetrics(metrics => metrics.AddMeter(ReportingTelemetry.SourceName));

        return services;
    }
}
