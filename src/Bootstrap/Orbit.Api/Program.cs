using System.Threading.RateLimiting;

using Microsoft.AspNetCore.RateLimiting;

using Orbit.Api.Observability;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Infrastructure;
using Orbit.Modules.Identity.Presentation;
using Orbit.ServiceDefaults;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.AddApiObservability();
builder.Services.AddProblemDetails();
builder.Services.AddOrbitPersistence();
builder.Services.AddAuthentication();
builder.Services.AddAuthorization();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter(IdentityPolicies.RegistrationRateLimit, limiter =>
    {
        limiter.PermitLimit = 10;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        limiter.QueueLimit = 0;
    });
});

string? orbitConnectionString = builder.Configuration.GetConnectionString("orbit");
if (!string.IsNullOrWhiteSpace(orbitConnectionString))
{
    builder.Services.AddIdentityModule(orbitConnectionString, builder.Configuration);
}
else if (!builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException("ConnectionStrings:orbit is required for Orbit.Api outside Development.");
}

WebApplication app = builder.Build();

app.UseApiObservability();
app.UseExceptionHandler();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapIdentityEndpoints();

app.Run();
