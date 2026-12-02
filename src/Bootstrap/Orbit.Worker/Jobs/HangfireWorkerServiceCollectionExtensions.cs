using Hangfire;
using Hangfire.PostgreSql;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Orbit.Worker.Jobs;

/// <summary>DI and dashboard registration helpers for Orbit's isolated Hangfire PostgreSQL job host.</summary>
public static class HangfireWorkerServiceCollectionExtensions
{
    public static IServiceCollection AddOrbitHangfireWorker(
        this IServiceCollection services,
        HangfireJobOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        string poolConnectionString = options.BuildPoolConnectionString();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(options);
        services.AddSingleton(options.OutboxCleanup);
        services.TryAddSingleton<IJobIdempotencyStore>(_ =>
            new PostgresJobIdempotencyStore(poolConnectionString, options.SchemaName, options.IdempotencyLeaseDuration));
        services.TryAddSingleton<OrbitJobRunner>();
        services.TryAddTransient<OutboxCleanupJob>();
        services.AddTransient<IOrbitJob>(sp => sp.GetRequiredService<OutboxCleanupJob>());

        services.AddHangfire(config =>
        {
            config
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings()
                .UseFilter(new TraceContextJobFilter())
                .UsePostgreSqlStorage(
                    bootstrap => bootstrap.UseNpgsqlConnection(poolConnectionString),
                    new PostgreSqlStorageOptions
                    {
                        SchemaName = options.SchemaName,
                        PrepareSchemaIfNecessary = options.PrepareSchemaIfNecessary,
                        QueuePollInterval = options.QueuePollInterval
                    });
        });

        services.AddHangfireServer(serverOptions =>
        {
            serverOptions.WorkerCount = options.WorkerCount;
            serverOptions.Queues = [.. options.Queues];
        });

        services.AddHostedService<HangfireRecurringJobsHostedService>();

        return services;
    }

    public static DashboardOptions CreateOrbitDashboardOptions(HangfireJobOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        return new DashboardOptions
        {
            Authorization = [],
            AsyncAuthorization = [new AdminPolicyDashboardAuthorizationFilter(options.DashboardAuthorizationPolicy)],
            DisplayStorageConnectionString = false,
            IgnoreAntiforgeryToken = false
        };
    }

    public static IEndpointConventionBuilder MapOrbitHangfireDashboard(
        this IEndpointRouteBuilder endpoints,
        HangfireJobOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        HangfireJobOptions resolvedOptions = options
            ?? endpoints.ServiceProvider.GetRequiredService<HangfireJobOptions>();
        DashboardOptions dashboardOptions = CreateOrbitDashboardOptions(resolvedOptions);

        return endpoints
            .MapHangfireDashboard(resolvedOptions.DashboardPath, dashboardOptions)
            .RequireAuthorization(resolvedOptions.DashboardAuthorizationPolicy);
    }

    public static IApplicationBuilder UseOrbitHangfireDashboard(
        this IApplicationBuilder app,
        HangfireJobOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(app);

        HangfireJobOptions resolvedOptions = options
            ?? app.ApplicationServices.GetRequiredService<HangfireJobOptions>();
        DashboardOptions dashboardOptions = CreateOrbitDashboardOptions(resolvedOptions);

        return app.UseHangfireDashboard(resolvedOptions.DashboardPath, dashboardOptions);
    }

    public static IServiceCollection AddOrbitRecurringJob<TJob>(
        this IServiceCollection services,
        string jobId,
        string cronExpression,
        bool enabled = true)
        where TJob : class, IOrbitJob
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        ArgumentException.ThrowIfNullOrWhiteSpace(cronExpression);

        services.TryAddTransient<TJob>();
        services.AddTransient<IOrbitJob>(sp => sp.GetRequiredService<TJob>());
        services.AddSingleton(new RecurringJobRegistration(jobId, cronExpression, enabled));

        return services;
    }
}

public sealed record RecurringJobRegistration(
    string JobId,
    string CronExpression,
    bool Enabled = true);

internal sealed class HangfireRecurringJobsHostedService(
    IRecurringJobManager recurringJobManager,
    HangfireJobOptions options,
    IEnumerable<RecurringJobRegistration> recurringJobs) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (options.OutboxCleanup.Enabled)
        {
            recurringJobManager.AddOrUpdate<OrbitJobRunner>(
                OutboxCleanupOptions.DefaultJobId,
                runner => runner.RunRegisteredJobAsync(OutboxCleanupOptions.DefaultJobId, null, CancellationToken.None),
                options.OutboxCleanup.CronExpression,
                new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
        }
        else
        {
            recurringJobManager.RemoveIfExists(OutboxCleanupOptions.DefaultJobId);
        }

        foreach (RecurringJobRegistration job in recurringJobs)
        {
            if (job.Enabled)
            {
                string registeredJobId = job.JobId;
                recurringJobManager.AddOrUpdate<OrbitJobRunner>(
                    registeredJobId,
                    runner => runner.RunRegisteredJobAsync(registeredJobId, null, CancellationToken.None),
                    job.CronExpression,
                    new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
            }
            else
            {
                recurringJobManager.RemoveIfExists(job.JobId);
            }
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
