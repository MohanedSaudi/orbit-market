using Microsoft.AspNetCore.Builder;

using Orbit.ServiceDefaults;
using Orbit.Worker;
using Orbit.Worker.Observability;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.AddWorkerObservability();
builder.Services.AddOrbitWorkerServices(builder.Configuration, builder.Environment);

WebApplication app = builder.Build();

app.UseWorkerObservability();
app.MapDefaultEndpoints();

await app.RunAsync();
