using System.Net;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Orbit.Api.Admin;
using Orbit.Api.Middleware;
using Orbit.Api.Observability;
using Orbit.Api.Security;
using Orbit.BuildingBlocks.Application.Security;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Infrastructure;
using Orbit.Modules.Ads.Presentation;
using Orbit.Modules.Catalog.Infrastructure;
using Orbit.Modules.Catalog.Presentation;
using Orbit.Modules.Fulfillment.Infrastructure;
using Orbit.Modules.Fulfillment.Presentation;
using Orbit.Modules.Identity.Infrastructure;
using Orbit.Modules.Identity.Presentation;
using Orbit.Modules.Inventory.Infrastructure;
using Orbit.Modules.Inventory.Presentation;
using Orbit.Modules.Notifications;
using Orbit.Modules.Ordering.Infrastructure;
using Orbit.Modules.Ordering.Presentation;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Presentation;
using Orbit.Modules.Pricing.Infrastructure;
using Orbit.Modules.Pricing.Presentation;
using Orbit.Modules.Reporting;
using Orbit.Modules.Reviews;
using Orbit.Modules.Vendors.Infrastructure;
using Orbit.Modules.Vendors.Presentation;
using Orbit.Modules.Vendors.Presentation.Stores;
using Orbit.ServiceDefaults;

using StackExchange.Redis;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.AddApiObservability();
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddProblemDetails();
builder.Services.AddOrbitPersistence();
builder.Services.AddHttpClient(KeycloakJwtBearerDefaults.HttpClientName);
builder.Services.AddSingleton<KeycloakOidcConfigurationProvider>();
builder.Services
    .AddAuthentication(KeycloakJwtBearerDefaults.AuthenticationScheme)
    .AddScheme<KeycloakJwtBearerOptions, KeycloakJwtBearerAuthenticationHandler>(
        KeycloakJwtBearerDefaults.AuthenticationScheme,
        options => builder.Configuration.GetSection(KeycloakJwtBearerOptions.SectionName).Bind(options));
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(IdentityPolicies.AdminOnly, policy => policy.RequireRole("Admin"));
    options.AddPolicy(
        IdentityPolicies.SupportImpersonator,
        policy => policy.RequireRole("Support", "SupportAgent", "SeniorSupport", "Admin"));
    options.AddStepUpMfaPolicy();
});
builder.Services.AddVendorsAuthorization();
builder.Services.AddCatalogAuthorization();
builder.Services.AddInventoryAuthorization();
builder.Services.AddOrderingAuthorization();
builder.Services.AddPaymentsAuthorization(builder.Configuration);
builder.Services.AddPricingAuthorization();
builder.Services.AddFulfillmentAuthorization();
builder.Services.AddAdsAuthorization();
builder.Services.AddReportingAuthorization();
builder.Services.AddReviewsAuthorization();
builder.Services.AddSingleton<IAuthorizationHandler, StepUpAuthorizationHandler>();
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, StepUpAuthorizationMiddlewareResultHandler>();

builder.Services.Configure<SessionRevocationMiddlewareOptions>(
    builder.Configuration.GetSection(SessionRevocationMiddlewareOptions.SectionName));
builder.Services.Configure<ApiImpersonationOptions>(
    builder.Configuration.GetSection(ApiImpersonationOptions.SectionName));

string? redisConnectionString = builder.Configuration.GetConnectionString("redis");
if (!string.IsNullOrWhiteSpace(redisConnectionString))
{
    ConfigurationOptions redisConfig = ConfigurationOptions.Parse(redisConnectionString);
    redisConfig.AbortOnConnectFail = false;
    ConnectionMultiplexer redisMultiplexer = ConnectionMultiplexer.Connect(redisConfig);

    builder.Services.TryAddSingleton<IConnectionMultiplexer>(redisMultiplexer);
    builder.Services.TryAddSingleton<IRevocationCheckStore, RedisRevocationCheckStore>();
}
else if (builder.Environment.IsDevelopment())
{
    builder.Services.TryAddSingleton<IRevocationCheckStore, DevelopmentNoOpRevocationCheckStore>();
}
else
{
    throw new InvalidOperationException("ConnectionStrings:redis is required for Orbit.Api outside Development.");
}

builder.Services.AddSingleton<SessionRevocationMiddleware>();
builder.Services.AddSingleton<ImpersonationMiddleware>();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    IConfigurationSection fwd = builder.Configuration.GetSection("ForwardedHeaders");
    options.ForwardLimit = fwd.GetValue<int?>("ForwardLimit") ?? 1;
    foreach (string proxy in fwd.GetSection("KnownProxies").Get<string[]>() ?? [])
    {
        if (IPAddress.TryParse(proxy, out IPAddress? ip))
        {
            options.KnownProxies.Add(ip);
        }
    }

    foreach (string network in fwd.GetSection("KnownNetworks").Get<string[]>() ?? [])
    {
        if (System.Net.IPNetwork.TryParse(network, out System.Net.IPNetwork parsed))
        {
            options.KnownIPNetworks.Add(parsed);
        }
    }
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(IdentityPolicies.RegistrationRateLimit, httpContext =>
    {
        string clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: clientIp,
            factory: static _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            });
    });
});

string? orbitConnectionString = builder.Configuration.GetConnectionString("orbit");
if (!string.IsNullOrWhiteSpace(orbitConnectionString))
{
    builder.Services.AddIdentityModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddVendorsModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddCatalogModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddInventoryModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddPricingModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddPaymentsModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddOrderingModule(orbitConnectionString);
    builder.Services.AddFulfillmentModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddAdsModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddNotificationsModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddReportingModule(orbitConnectionString, builder.Configuration);
    builder.Services.AddReviewsModule(orbitConnectionString, builder.Configuration);
}
else if (!builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException("ConnectionStrings:orbit is required for Orbit.Api outside Development.");
}

string? rabbitMqConnectionString = builder.Configuration.GetConnectionString("rabbitmq");
if (!string.IsNullOrWhiteSpace(rabbitMqConnectionString))
{
    builder.Services.AddOrbitRabbitMqPublisher(new RabbitMqOptions
    {
        ConnectionString = rabbitMqConnectionString,
    });
}

builder.Services.AddAdminDlqReplay();

WebApplication app = builder.Build();

app.UseForwardedHeaders();
app.UseApiObservability();
app.UseExceptionHandler();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<SessionRevocationMiddleware>();
app.UseMiddleware<ImpersonationMiddleware>();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapVendorsEndpoints();
app.MapCatalogEndpoints();
app.MapInventoryEndpoints();
app.MapIdentityEndpoints();
app.MapOrderingEndpoints();
app.MapPaymentsEndpoints();
app.MapPricingEndpoints();
app.MapFulfillmentEndpoints();
app.MapAdsEndpoints();
app.MapReportingEndpoints();
app.MapReviewsEndpoints();
app.MapAdminEndpoints();

app.Run();

public partial class Program;
