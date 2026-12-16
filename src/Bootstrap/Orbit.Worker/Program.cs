using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Infrastructure;
using Orbit.Modules.Identity.Infrastructure.Jobs;
using Orbit.Modules.Notifications;
using Orbit.Modules.Notifications.Jobs;
using Orbit.Modules.Ordering.Infrastructure;
using Orbit.Modules.Ordering.Infrastructure.Jobs;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Infrastructure.Jobs;
using Orbit.Modules.Pricing.Infrastructure;
using Orbit.Modules.Pricing.Infrastructure.Jobs;
using Orbit.Modules.Reporting;
using Orbit.Modules.Reporting.Consumers;
using Orbit.Modules.Reviews;
using Orbit.Modules.Reviews.Consumers;
using Orbit.Modules.Vendors.Infrastructure;
using Orbit.Modules.Vendors.Infrastructure.Jobs;
using Orbit.Modules.Vendors.Infrastructure.Messaging;
using Orbit.ServiceDefaults;
using Orbit.Worker.Jobs;
using Orbit.Worker.Observability;
using Orbit.Worker.Outbox;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.AddWorkerObservability();
builder.Services.AddOrbitPersistence();

IntegrationEventTypeRegistry eventTypeRegistry = new();
eventTypeRegistry.RegisterIdentityIntegrationEvents();
eventTypeRegistry.RegisterOrderingIntegrationEvents();
eventTypeRegistry.RegisterPaymentsIntegrationEvents();
eventTypeRegistry.RegisterPricingIntegrationEvents();
eventTypeRegistry.RegisterVendorsIntegrationEvents();
eventTypeRegistry.RegisterVendorsConsumedEvents();
eventTypeRegistry.RegisterReviewsConsumedEvents();
builder.Services.AddSingleton<IIntegrationEventTypeRegistry>(eventTypeRegistry);

string? orbitConnectionString = builder.Configuration.GetConnectionString("orbit");
if (!string.IsNullOrWhiteSpace(orbitConnectionString))
{
    builder.Services.AddIdentityModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddVendorsModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddVendorsConsumers();
    builder.Services.AddPricingModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddOrderingModule(orbitConnectionString);
    builder.Services.AddPaymentsModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddNotificationsModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddReportingModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddReportingConsumers();
    builder.Services.AddReviewsModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddReviewsConsumers();

    builder.Services.AddOutboxSchema(
        IdentityModule.ModuleName,
        IdentityModule.SchemaName,
        sp => sp.GetRequiredService<IDbConnectionFactory>());
    builder.Services.AddOutboxSchema(
        OrderingModule.ModuleName,
        OrderingModule.SchemaName,
        sp => sp.GetRequiredService<IDbConnectionFactory>());
    builder.Services.AddOutboxSchema(
        PaymentsModule.ModuleName,
        PaymentsModule.SchemaName,
        sp => sp.GetRequiredService<IDbConnectionFactory>());
    builder.Services.AddOutboxSchema(
        PricingModule.ModuleName,
        PricingModule.SchemaName,
        sp => sp.GetRequiredService<IDbConnectionFactory>());
    builder.Services.AddOutboxSchema(
        VendorsModule.ModuleName,
        VendorsModule.SchemaName,
        sp => sp.GetRequiredService<IDbConnectionFactory>());
    builder.Services.AddOutboxSchema(
        ReviewsModule.ModuleName,
        ReviewsModule.SchemaName,
        sp => sp.GetRequiredService<IDbConnectionFactory>());

    builder.Services.AddOrbitRecurringJob<IdentityAnonymizeUsersWorkerJob>(
        AnonymizeUsersJob.JobId,
        AnonymizeUsersJob.DefaultCronExpression);

    builder.Services.AddOrbitRecurringJob<OrderingExpireCartsWorkerJob>(
        ExpireCartsJob.JobId,
        ExpireCartsJob.DefaultCronExpression);

    builder.Services.AddOrbitRecurringJob<OrderingCloseReturnWindowsWorkerJob>(
        CloseReturnWindowsJob.JobId,
        CloseReturnWindowsJob.DefaultCronExpression);

    builder.Services.AddOrbitRecurringJob<PaymentsReconciliationWorkerJob>(
        ReconciliationJob.JobId,
        ReconciliationJob.DefaultCronExpression);

    builder.Services.AddOrbitRecurringJob<NotificationsRetryFailedWorkerJob>(
        RetryFailedNotificationsJob.JobId,
        RetryFailedNotificationsJob.DefaultCronExpression);

    builder.Services.AddOrbitRecurringJob<PricingExpirePromotionsWorkerJob>(
        ExpirePromotionsJob.JobId,
        ExpirePromotionsJob.DefaultCronExpression);

    builder.Services.AddOrbitRecurringJob<VendorsRecalculateTiersWorkerJob>(
        RecalculateTiersJob.JobId,
        RecalculateTiersJob.DefaultCronExpression);
}
else if (!builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException("ConnectionStrings:orbit is required for Orbit.Worker outside Development.");
}

string? hangfireConnectionString = builder.Configuration.GetConnectionString("hangfire");
if (!string.IsNullOrWhiteSpace(hangfireConnectionString))
{
    HangfireJobOptions hangfireOptions = new()
    {
        ConnectionString = hangfireConnectionString,
    };
    builder.Configuration.GetSection(HangfireJobOptions.SectionName).Bind(hangfireOptions);
    builder.Services.AddOrbitHangfireWorker(hangfireOptions);
    builder.Services.AddSingleton<INotificationRetryScheduler, HangfireNotificationRetryScheduler>();
}

string? rabbitMqConnectionString = builder.Configuration.GetConnectionString("rabbitmq");
if (!string.IsNullOrWhiteSpace(rabbitMqConnectionString))
{
    builder.Services.AddOrbitRabbitMqPublisher(new RabbitMqOptions
    {
        ConnectionString = rabbitMqConnectionString,
    });
    builder.Services.AddOrbitOutboxPublisherWorker(new OutboxPublisherOptions());
}

WebApplication app = builder.Build();

app.UseWorkerObservability();
app.MapDefaultEndpoints();

await app.RunAsync();
