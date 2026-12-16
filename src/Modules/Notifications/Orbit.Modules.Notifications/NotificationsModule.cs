using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using Npgsql;

using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Notifications.Channels;
using Orbit.Modules.Notifications.Consumers;
using Orbit.Modules.Notifications.Contracts;
using Orbit.Modules.Notifications.Jobs;
using Orbit.Modules.Notifications.Persistence;
using Orbit.Modules.Notifications.Rendering;

namespace Orbit.Modules.Notifications;

internal sealed class NotificationsApi : INotificationsApi;

public static class NotificationsModule
{
    public const string ModuleName = "notifications";
    public const string SchemaName = NotificationsDbContext.SchemaName;

    public static IServiceCollection AddNotificationsModule(
        this IServiceCollection services,
        string connectionString,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);

        if (configuration is not null)
        {
            services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.SectionName));
            services.Configure<SmsOptions>(configuration.GetSection(SmsOptions.SectionName));
            services.Configure<NotificationRetryOptions>(configuration.GetSection(NotificationRetryOptions.SectionName));
            services.Configure<NotificationRoutingOptions>(configuration.GetSection(NotificationRoutingOptions.SectionName));
        }
        else
        {
            services.AddOptions<EmailOptions>();
            services.AddOptions<SmsOptions>();
            services.AddOptions<NotificationRetryOptions>();
            services.AddOptions<NotificationRoutingOptions>();
        }

        services.AddDbContext<NotificationsDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", NotificationsDbContext.SchemaName)));

        services.TryAddSingleton<IDbConnectionFactory>(_ =>
            new NpgsqlConnectionFactory(NpgsqlDataSource.Create(connectionString), ownsDataSources: true));

        services.AddScoped<INotificationInboxStore, PostgresNotificationInboxStore>();
        services.AddScoped<INotificationPreferenceStore, PostgresNotificationPreferenceStore>();
        services.AddScoped<INotificationPiiEraser, PostgresNotificationPiiEraser>();
        services.AddScoped<ILocalizedTemplateStore, LocalizedTemplateStore>();

        services.TryAddSingleton<ISmtpTransport, SmtpClientTransport>();
        services.AddSingleton<SmtpEmailSender>();
        services.AddHttpClient<SesEmailSender>((sp, client) =>
        {
            EmailOptions cfg = sp.GetRequiredService<IOptions<EmailOptions>>().Value;
            if (cfg.Timeout > TimeSpan.Zero)
            {
                client.Timeout = cfg.Timeout;
            }
        });
        services.TryAddTransient<IEmailSender, EmailSender>();
        services.TryAddSingleton<ISmsSender, EgyptSmsSenderStub>();
        services.TryAddSingleton<INotificationRetryScheduler, NoOpNotificationRetryScheduler>();

        services.AddScoped<NotificationDispatchService>();
        services.AddScoped<NotificationConsumerDispatcher>();
        services.AddScoped<INotificationsApi, NotificationsApi>();
        services.AddSingleton<RetryFailedNotificationsJob>();

        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddSource(NotificationsTelemetry.SourceName))
            .WithMetrics(metrics => metrics.AddMeter(NotificationsTelemetry.SourceName));

        return services;
    }
}
