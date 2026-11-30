using Microsoft.AspNetCore.Builder;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Infrastructure;
using Orbit.ServiceDefaults;
using Orbit.Worker.Observability;
using Orbit.Worker.Outbox;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.AddWorkerObservability();
builder.Services.AddOrbitPersistence();

IntegrationEventTypeRegistry eventTypeRegistry = new();
eventTypeRegistry.RegisterIdentityIntegrationEvents();
builder.Services.AddSingleton<IIntegrationEventTypeRegistry>(eventTypeRegistry);

string? orbitConnectionString = builder.Configuration.GetConnectionString("orbit");
if (!string.IsNullOrWhiteSpace(orbitConnectionString))
{
    builder.Services.AddIdentityModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddOutboxSchema(
        IdentityModule.ModuleName,
        IdentityModule.SchemaName,
        sp => sp.GetRequiredService<IDbConnectionFactory>());
}
else if (!builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException("ConnectionStrings:orbit is required for Orbit.Worker outside Development.");
}

string? rabbitMqConnectionString = builder.Configuration.GetConnectionString("rabbitmq");
if (!string.IsNullOrWhiteSpace(rabbitMqConnectionString))
{
    builder.Services.AddOrbitRabbitMqPublisher(new RabbitMqOptions
    {
        ConnectionString = rabbitMqConnectionString
    });
    builder.Services.AddOrbitOutboxPublisherWorker(new OutboxPublisherOptions());
}

WebApplication app = builder.Build();

app.UseWorkerObservability();
app.MapDefaultEndpoints();

await app.RunAsync();
