using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

using Orbit.BuildingBlocks.Infrastructure.Observability;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Observability;

public sealed class HealthCheckEndpointsTests
{
    [Fact]
    public async Task Live_Returns200_EvenWhenReadinessDependenciesAreUnhealthy()
    {
        await using WebApplication app = await StartTestHostAsync(builder =>
        {
            builder.Services.AddHealthChecks()
                .AddCheck("postgres", () => HealthCheckResult.Unhealthy("postgres down"), ["ready"])
                .AddCheck("rabbitmq", () => HealthCheckResult.Unhealthy("rabbitmq down"), ["ready"])
                .AddCheck("redis", () => HealthCheckResult.Unhealthy("redis down"), ["ready"]);
        });

        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage liveResponse = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);

        string liveBody = await liveResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using JsonDocument doc = JsonDocument.Parse(liveBody);
        Assert.Equal("Healthy", doc.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Ready_Returns200_WhenAllDependenciesHealthy_And503_WhenAnyDependencyDown()
    {
        bool postgresHealthy = true;
        bool rabbitHealthy = true;
        bool redisHealthy = true;

        await using WebApplication app = await StartTestHostAsync(builder =>
        {
            builder.Services.AddHealthChecks()
                .AddCheck("postgres", () => postgresHealthy ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Host=secret;Password=pw"), ["ready"])
                .AddCheck("rabbitmq", () => rabbitHealthy ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("amqp://user:pass@host"), ["ready"])
                .AddCheck("redis", () => redisHealthy ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("redis down"), ["ready"]);
        });

        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage okResponse = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);

        string okBody = await okResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using (JsonDocument okDoc = JsonDocument.Parse(okBody))
        {
            Assert.Equal("Healthy", okDoc.RootElement.GetProperty("status").GetString());
        }

        // Simulate RabbitMQ down -> /health/ready returns 503 while /health/live stays 200
        rabbitHealthy = false;
        using HttpResponseMessage downResponse = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, downResponse.StatusCode);

        string downBody = await downResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("amqp://user:pass@host", downBody, StringComparison.Ordinal);

        using (JsonDocument downDoc = JsonDocument.Parse(downBody))
        {
            Assert.Equal("Unhealthy", downDoc.RootElement.GetProperty("status").GetString());
        }

        using HttpResponseMessage liveWhileDown = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, liveWhileDown.StatusCode);

        // Simulate Postgres down
        rabbitHealthy = true;
        postgresHealthy = false;
        using HttpResponseMessage pgDownResponse = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, pgDownResponse.StatusCode);

        string pgDownBody = await pgDownResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("Password=pw", pgDownBody, StringComparison.Ordinal);

        // Simulate Redis down
        postgresHealthy = true;
        redisHealthy = false;
        using HttpResponseMessage redisDownResponse = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, redisDownResponse.StatusCode);
    }

    [Fact]
    public async Task DependencyHealthChecks_ReturnUnhealthy_WhenConfiguredEndpointsAreUnreachable()
    {
        await using WebApplication app = await StartTestHostAsync(builder =>
        {
            builder.Services.AddHealthChecks()
                .AddOrbitPostgresHealthCheck("Host=127.0.0.1;Port=1;Database=orbit;Username=orbit;Password=secret;Timeout=1")
                .AddOrbitRabbitMqHealthCheck("amqp://guest:secret@127.0.0.1:1/");
        });

        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage liveResponse = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);

        using HttpResponseMessage readyResponse = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, readyResponse.StatusCode);

        string readyBody = await readyResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("secret", readyBody, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<WebApplication> StartTestHostAsync(Action<WebApplicationBuilder> configure)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.WebHost.UseTestServer();
        builder.AddOrbitObservability(options =>
        {
            options.ServiceName = "Orbit.HealthTest";
            options.EnableConsoleJsonLogging = false;
            options.EnableRuntimeInstrumentation = false;
        });

        configure(builder);

        WebApplication app = builder.Build();
        app.UseOrbitObservability();
        app.MapOrbitHealthChecks();
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }
}
