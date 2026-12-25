using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Reporting.Contracts;
using Orbit.Modules.Reporting.Exports;
using Orbit.Modules.Reporting.Persistence;
using Orbit.Modules.Reporting.Projections;
using Orbit.Modules.Reporting.RebuildProjection;

namespace Orbit.Modules.Reporting;

internal sealed class ReportingApi : IReportingApi;

internal interface IReportingUnitOfWork : IUnitOfWork;

internal sealed class ReportingUnitOfWork(ReportingDbContext dbContext) : IReportingUnitOfWork
{
    private readonly EfUnitOfWork<ReportingDbContext> _inner = new(dbContext);

    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
        => _inner.BeginTransactionAsync(cancellationToken);
}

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

        services.AddScoped<IReportingUnitOfWork, ReportingUnitOfWork>();
        services.AddModuleUnitOfWork<ReportingDbContext, IReportingUnitOfWork>();

        services.AddScoped<DailyVendorSalesProjection>();
        services.AddScoped<IDailyVendorSalesReader>(sp => sp.GetRequiredService<DailyVendorSalesProjection>());
        services.AddScoped<FunnelProjection>();
        services.AddScoped<IFunnelReader>(sp => sp.GetRequiredService<FunnelProjection>());
        services.AddScoped<GmvProjection>();
        services.AddScoped<IGmvReader>(sp => sp.GetRequiredService<GmvProjection>());
        services.AddScoped<TakeRateProjection>();
        services.AddScoped<ITakeRateReader>(sp => sp.GetRequiredService<TakeRateProjection>());
        services.AddScoped<DailyPromoRedemptionProjection>();
        services.AddScoped<IDailyPromoRedemptionReader>(sp => sp.GetRequiredService<DailyPromoRedemptionProjection>());
        services.AddScoped<DailyReviewSummaryProjection>();
        services.AddScoped<IDailyReviewSummaryReader>(sp => sp.GetRequiredService<DailyReviewSummaryProjection>());
        services.AddScoped<DailyAdCampaignMetricsProjection>();
        services.AddScoped<IDailyAdCampaignMetricsReader>(sp => sp.GetRequiredService<DailyAdCampaignMetricsProjection>());
        services.AddScoped<DailyAdPlacementExpiryProjection>();
        services.AddScoped<IDailyAdPlacementExpiryReader>(sp => sp.GetRequiredService<DailyAdPlacementExpiryProjection>());

        services.AddSingleton<CsvExporter>();
        services.AddSingleton<XlsxExporter>();
        services.AddSingleton<PdfExporter>();
        services.TryAddSingleton<IExportArtifactStore, InMemoryExportArtifactStore>();
        services.TryAddSingleton<IReportExportScheduler, NoOpReportExportScheduler>();
        services.AddSingleton<ExportJob>();

        services.AddScoped<IReportingProjectionRebuilder, ReportingProjectionRebuilder>();
        services.AddScoped<IReportingApi, ReportingApi>();

        services.AddOrbitDispatcher(options =>
            options.RegisterServicesFromAssemblyContaining<ReportingDbContext>());

        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddSource(ReportingTelemetry.SourceName))
            .WithMetrics(metrics => metrics.AddMeter(ReportingTelemetry.SourceName));

        return services;
    }
}
