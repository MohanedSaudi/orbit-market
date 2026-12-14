using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Npgsql;

using OpenTelemetry;
using OpenTelemetry.Trace;

using Orbit.Api.Observability;
using Orbit.Bff.Observability;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Observability;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Publisher;
using Orbit.Worker.Observability;
using Orbit.Worker.Outbox;

using Yarp.ReverseProxy.Forwarder;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Observability;

public sealed class TracePropagationSmokeTests
{
    [Fact]
    public async Task BffToApi_PropagatesSingleTraceId_AndCorrelationId_AndRecordsRedMetrics()
    {
        var exportedActivities = new ConcurrentActivityCollection();
        var metricMeasurements = new ConcurrentQueue<(string Instrument, double Value)>();

        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == OrbitObservabilityTelemetry.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
            metricMeasurements.Enqueue((instrument.Name, measurement)));
        meterListener.SetMeasurementEventCallback<double>((instrument, measurement, _, _) =>
            metricMeasurements.Enqueue((instrument.Name, measurement)));
        meterListener.Start();

        await using var apiFactory = new ApiTestFactory(exportedActivities);
        using HttpMessageHandler apiHandler = apiFactory.Server.CreateHandler();
        await using var bffFactory = new BffTestFactory(apiHandler, exportedActivities);

        using HttpClient bffClient = bffFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/observability-probe");
        request.Headers.Add(OrbitCorrelationContext.HeaderName, "corr-smoke-123");

        using HttpResponseMessage response = await bffClient.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues(OrbitCorrelationContext.HeaderName, out IEnumerable<string>? corrHeaders));
        Assert.Contains("corr-smoke-123", corrHeaders);
        _ = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Wait for both TestServer hosts to finish stopping and exporting their ActivityKind.Server spans.
        Activity[] activities = await WaitForActivitiesAsync(
            exportedActivities,
            () =>
            {
                apiFactory.Services.GetService<TracerProvider>()?.ForceFlush();
                bffFactory.Services.GetService<TracerProvider>()?.ForceFlush();
            },
            static spans => spans.Count(a =>
                a.Kind == ActivityKind.Server &&
                a.GetTagItem("url.path")?.ToString() == "/api/v1/observability-probe") >= 2,
            TestContext.Current.CancellationToken);
        Assert.Contains(activities, a => a.Source.Name.Contains("AspNetCore", StringComparison.Ordinal));

        // Simulate outbox persistence + RabbitMQ publish + consume preserving the API traceparent
        Activity? apiActivity = activities.FirstOrDefault(a =>
            a.Kind == ActivityKind.Server &&
            a.GetTagItem("url.path")?.ToString() == "/api/v1/observability-probe");

        Assert.NotNull(apiActivity);
        string expectedTraceId = apiActivity.TraceId.ToHexString();

        // All spans from BFF and API must share the exact same W3C TraceId
        Activity? bffServerSpan = activities.FirstOrDefault(a =>
            a.Kind == ActivityKind.Server &&
            a.GetTagItem("url.path")?.ToString() == "/api/v1/observability-probe" &&
            !ReferenceEquals(a, apiActivity));
        Assert.NotNull(bffServerSpan);
        Assert.Equal(bffServerSpan.TraceId, apiActivity.TraceId);

        Activity[] relatedSpans = [.. activities.Where(a => a.TraceId.ToHexString() == expectedTraceId)];
        Assert.True(relatedSpans.Length >= 2, $"Expected at least BFF + API spans on TraceId {expectedTraceId}, found {relatedSpans.Length}.");

        // Verify RED metrics were recorded
        Assert.Contains(metricMeasurements, m => m.Instrument == OrbitObservabilityTelemetry.HttpRequestsCounterName && m.Value >= 1);
        Assert.Contains(metricMeasurements, m => m.Instrument == OrbitObservabilityTelemetry.HttpRequestDurationHistogramName);
    }

    [Fact]
    public async Task WorkerHost_ExposesHealthEndpoints_AndOutboxLagGauge()
    {
        var gaugeMeasurements = new ConcurrentQueue<(string Instrument, double Value)>();
        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == OrbitObservabilityTelemetry.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
            gaugeMeasurements.Enqueue((instrument.Name, measurement)));
        meterListener.SetMeasurementEventCallback<double>((instrument, measurement, _, _) =>
            gaugeMeasurements.Enqueue((instrument.Name, measurement)));
        meterListener.Start();

        OrbitObservabilityTelemetry.RecordOutboxLag("identity", "identity", pendingCount: 3, lagSeconds: 12.5);
        meterListener.RecordObservableInstruments();

        Assert.Contains(gaugeMeasurements, m => m.Instrument == OrbitObservabilityTelemetry.OutboxPendingGaugeName && m.Value >= 3);
        Assert.Contains(gaugeMeasurements, m => m.Instrument == OrbitObservabilityTelemetry.OutboxLagSecondsGaugeName && m.Value >= 12.5);

        await using var workerFactory = new WorkerTestFactory();
        using HttpClient client = workerFactory.CreateClient();

        using HttpResponseMessage liveResponse = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);

        using HttpResponseMessage readyResponse = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, readyResponse.StatusCode);
    }

    internal static async Task<Activity[]> WaitForActivitiesAsync(
        ConcurrentActivityCollection exportedActivities,
        Action flush,
        Func<Activity[], bool> predicate,
        CancellationToken cancellationToken)
    {
        long startedAt = Stopwatch.GetTimestamp();
        TimeSpan timeout = TimeSpan.FromSeconds(5);

        while (true)
        {
            flush();
            Activity[] snapshot = [.. exportedActivities];
            if (predicate(snapshot) || Stopwatch.GetElapsedTime(startedAt) >= timeout)
            {
                return snapshot;
            }

            await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class ApiTestFactory(ICollection<Activity> exportedActivities)
        : WebApplicationFactory<ApiHostMarker>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Development);
            builder.ConfigureServices(services =>
            {
                services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddInMemoryExporter(exportedActivities));
            });
            builder.Configure(app =>
            {
                app.UseOrbitObservability();
                app.UseRouting();
                app.UseEndpoints(endpoints =>
                {
                    endpoints.MapOrbitHealthChecks();
                    endpoints.MapGet("/api/v1/observability-probe", (HttpContext ctx) =>
                    {
                        string? traceId = Activity.Current?.TraceId.ToHexString();
                        string? correlationId = OrbitCorrelationContext.Current;
                        return Results.Ok(new { traceId, correlationId });
                    });
                });
            });
        }
    }

    private sealed class BffTestFactory(HttpMessageHandler apiHandler, ICollection<Activity> exportedActivities)
        : WebApplicationFactory<BffHostMarker>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Development);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Bff:Oidc:Authority"] = "https://keycloak.test/realms/orbit",
                    ["Bff:Oidc:ClientId"] = "orbit-bff",
                    ["Bff:Oidc:ClientSecret"] = "test-secret",
                    ["ReverseProxy:Clusters:orbit-api:Destinations:default:Address"] = "https://orbit-api.internal",
                });
            });
            builder.ConfigureServices(services =>
            {
                services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddInMemoryExporter(exportedActivities));
                services.RemoveAll<IForwarderHttpClientFactory>();
                services.AddSingleton<IForwarderHttpClientFactory>(new DelegatingForwarderFactory(apiHandler));
            });
        }
    }

    private sealed class WorkerTestFactory : WebApplicationFactory<WorkerHostMarker>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Development);
        }
    }

    private sealed class DelegatingForwarderFactory(HttpMessageHandler handler) : IForwarderHttpClientFactory
    {
        public HttpMessageInvoker CreateClient(ForwarderHttpClientContext context) =>
            new(new W3CPropagatingHandler(handler), disposeHandler: false);
    }

    private sealed class W3CPropagatingHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Activity.Current is { } current)
            {
                DistributedContextPropagator.Current.Inject(current, request, static (carrier, key, value) =>
                {
                    if (carrier is HttpRequestMessage msg && !string.IsNullOrWhiteSpace(key) && value is not null)
                    {
                        msg.Headers.TryAddWithoutValidation(key, value);
                    }
                });
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}

[Collection(MessagingPublisherTestSuite.Name)]
public sealed class EndToEndTracePropagationIntegrationTests(
    PostgresFixture postgresFixture,
    RabbitMqFixture rabbitMqFixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task HttpBffToApi_PostgresOutbox_RabbitMqPublishAndConsume_SharesSingleTraceId()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string schema = $"obs_trace_{Guid.NewGuid():N}"[..24];
        string moduleName = $"obstrace{Guid.NewGuid():N}"[..16];

        await using (NpgsqlConnection adminConn = await postgresFixture.OpenAdminConnectionAsync(ct))
        {
            await using NpgsqlCommand cmd = adminConn.CreateCommand();
            cmd.CommandText = $"""
                CREATE SCHEMA "{schema}";
                CREATE TABLE "{schema}".outbox_messages (
                    event_id uuid PRIMARY KEY,
                    type varchar(256) NOT NULL,
                    version int NOT NULL,
                    occurred_at timestamptz NOT NULL,
                    correlation_id varchar(128) NULL,
                    causation_id varchar(128) NULL,
                    trace_parent varchar(128) NULL,
                    aggregate_id varchar(128) NOT NULL,
                    aggregate_version bigint NOT NULL,
                    payload jsonb NOT NULL,
                    processed_at timestamptz NULL,
                    error varchar(2000) NULL,
                    attempt_count integer NOT NULL DEFAULT 0,
                    next_attempt_at timestamptz NULL,
                    quarantined_at timestamptz NULL
                );
                CREATE TABLE "{schema}".inbox_messages (
                    event_id uuid PRIMARY KEY,
                    type varchar(256) NOT NULL,
                    version int NOT NULL,
                    occurred_at timestamptz NOT NULL,
                    correlation_id varchar(128) NULL,
                    causation_id varchar(128) NULL,
                    trace_parent varchar(128) NULL,
                    aggregate_id varchar(128) NOT NULL,
                    aggregate_version bigint NOT NULL,
                    payload jsonb NOT NULL,
                    processed_at timestamptz NOT NULL,
                    error varchar(2000) NULL
                );
                """;
            await cmd.ExecuteNonQueryAsync(ct);
        }

        var exportedActivities = new ConcurrentActivityCollection();
        var consumedSignal = new TaskCompletionSource<(string? TraceId, string? CorrelationId)>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var apiFactory = new IntegrationApiFactory(postgresFixture.AdminConnectionString, schema, exportedActivities);
        using HttpMessageHandler apiHandler = apiFactory.Server.CreateHandler();
        await using var bffFactory = new IntegrationBffFactory(apiHandler, exportedActivities);

        // Start consumer + outbox worker connected to the same Postgres + RabbitMQ Testcontainers
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<ProbeOrderEvent>("orbit.observability.probe-order", version: 1);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing
                .AddSource(OrbitObservabilityTelemetry.AllActivitySourceNames)
                .AddInMemoryExporter(exportedActivities));

        var connectionFactory = new NpgsqlConnectionFactory(
            NpgsqlDataSource.Create(postgresFixture.AdminConnectionString),
            ownsDataSources: true);
        services.AddSingleton<IDbConnectionFactory>(connectionFactory);

        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMqFixture.ConnectionString };
        services.AddOrbitRabbitMqPublisher(rabbitOptions);
        services.AddOrbitOutboxPublisherWorker(new OutboxPublisherOptions { PollInterval = TimeSpan.FromMilliseconds(100) });
        services.AddOutboxSchema(moduleName, schema, sp => sp.GetRequiredService<IDbConnectionFactory>());

        services.AddSingleton(consumedSignal);
        services.AddScoped<IIntegrationEventHandler<ProbeOrderEvent>, ProbeOrderHandler>();
        string queueName = $"{moduleName}.probe-queue";
        services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForDapper(
            queueName: queueName,
            consumerModule: moduleName,
            schema: schema,
            publisherModule: moduleName,
            routingKeys: ["orbit.observability.probe-order"]));
        services.AddOrbitRabbitMqConsumer(new RabbitMqConsumerOptions(), r => r.Register<ProbeOrderEvent>("orbit.observability.probe-order", 1));

        await using ServiceProvider workerSp = services.BuildServiceProvider();
        await workerSp.GetRequiredService<RabbitMqTopologyInitializer>().InitializeAsync(
            [moduleName],
            [new ConsumerQueueTopology(moduleName, queueName, ["orbit.observability.probe-order"])],
            ct);

        RabbitMqConsumerHost consumerHost = workerSp.GetServices<IHostedService>().OfType<RabbitMqConsumerHost>().Single();
        OutboxPublisherWorker outboxWorker = workerSp.GetServices<IHostedService>().OfType<OutboxPublisherWorker>().Single();

        await consumerHost.StartAsync(ct);
        await consumerHost.WaitUntilReadyAsync(ct);

        bool consumerStopped = false;
        try
        {
            using HttpClient bffClient = bffFactory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
            });

            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/observability-outbox-probe");
            request.Headers.Add("X-CSRF", "1");
            request.Headers.Add("Origin", "https://localhost");
            request.Headers.Add(OrbitCorrelationContext.HeaderName, "corr-e2e-777");

            using HttpResponseMessage response = await bffClient.SendAsync(request, ct);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            _ = await response.Content.ReadAsStringAsync(ct);

            await outboxWorker.PollOnceAsync(ct);

            (string? consumedTraceId, string? consumedCorrelationId) = await consumedSignal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);

            // Wait for graceful drain so the consumer's PostgreSQL commit completes and stops the messaging.consume Activity.
            await consumerHost.StopAsync(ct);
            consumerStopped = true;

            Assert.Equal("corr-e2e-777", consumedCorrelationId);
            Assert.False(string.IsNullOrWhiteSpace(consumedTraceId));

            Activity[] allSpans = await TracePropagationSmokeTests.WaitForActivitiesAsync(
                exportedActivities,
                () =>
                {
                    apiFactory.Services.GetService<TracerProvider>()?.ForceFlush();
                    bffFactory.Services.GetService<TracerProvider>()?.ForceFlush();
                    workerSp.GetService<TracerProvider>()?.ForceFlush();
                },
                spans => spans.Count(a =>
                    a.TraceId.ToHexString() == consumedTraceId &&
                    a.Kind == ActivityKind.Server) >= 2,
                ct);
            Activity[] sameTraceSpans = [.. allSpans.Where(a => a.TraceId.ToHexString() == consumedTraceId)];

            Assert.Contains(sameTraceSpans, a => a.OperationName == "messaging.publish");
            Assert.Contains(sameTraceSpans, a => a.OperationName == "messaging.consume");
            Assert.Contains(sameTraceSpans, a =>
                a.Source.Name.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.DisplayName, "postgresql", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(sameTraceSpans, a => a.Kind == ActivityKind.Server && a.GetTagItem("url.path")?.ToString() == "/api/v1/observability-outbox-probe");
            Assert.True(sameTraceSpans.Count(a => a.Kind == ActivityKind.Server) >= 2, "Expected both BFF and API server spans on the same TraceId.");
        }
        finally
        {
            if (!consumerStopped)
            {
                await consumerHost.StopAsync(CancellationToken.None);
            }
        }
    }

    public sealed record ProbeOrderEvent(string OrderNumber);

    private sealed class ProbeOrderHandler(TaskCompletionSource<(string?, string?)> signal)
        : IIntegrationEventHandler<ProbeOrderEvent>
    {
        public Task HandleAsync(ConsumeContext<ProbeOrderEvent> context, CancellationToken cancellationToken)
        {
            signal.TrySetResult((Activity.Current?.TraceId.ToHexString(), context.CorrelationId));
            return Task.CompletedTask;
        }
    }

    private sealed class IntegrationApiFactory(string connectionString, string schema, ICollection<Activity> exported)
        : WebApplicationFactory<ApiHostMarker>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Development);
            builder.ConfigureServices(services =>
            {
                services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
                services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddInMemoryExporter(exported));
            });
            builder.Configure(app =>
            {
                app.UseOrbitObservability();
                app.UseRouting();
                app.UseEndpoints(endpoints =>
                {
                    endpoints.MapPost("/api/v1/observability-outbox-probe", async (NpgsqlDataSource dataSource, IOutboxContext outboxContext, CancellationToken ct) =>
                    {
                        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(ct);
                        await using var cmd = conn.CreateCommand();
                        cmd.CommandText = $"""
                            INSERT INTO "{schema}".outbox_messages
                                (event_id, type, version, occurred_at, correlation_id, causation_id, trace_parent, aggregate_id, aggregate_version, payload)
                            VALUES
                                (@eventId, 'orbit.observability.probe-order', 1, @occurredAt, @corr, NULL, @tp, 'ord-1', 1, @payload::jsonb);
                            """;
                        cmd.Parameters.AddWithValue("eventId", Guid.CreateVersion7());
                        cmd.Parameters.AddWithValue("occurredAt", TimeProvider.System.GetUtcNow());
                        cmd.Parameters.AddWithValue("corr", (object?)outboxContext.CorrelationId ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("tp", (object?)outboxContext.TraceParent ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("payload", "{\"orderNumber\":\"ORD-1\"}");
                        await cmd.ExecuteNonQueryAsync(ct);
                        return Results.Accepted();
                    });
                });
            });
        }
    }

    private sealed class IntegrationBffFactory(HttpMessageHandler apiHandler, ICollection<Activity> exported)
        : WebApplicationFactory<BffHostMarker>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Development);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Bff:Oidc:Authority"] = "https://keycloak.test/realms/orbit",
                    ["Bff:Oidc:ClientId"] = "orbit-bff",
                    ["Bff:Oidc:ClientSecret"] = "test-secret",
                    ["Bff:Security:AllowedOrigins:0"] = "https://localhost",
                    ["ReverseProxy:Clusters:orbit-api:Destinations:default:Address"] = "https://orbit-api.internal",
                });
            });
            builder.ConfigureServices(services =>
            {
                services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddInMemoryExporter(exported));
                services.RemoveAll<IForwarderHttpClientFactory>();
                services.AddSingleton<IForwarderHttpClientFactory>(new DelegatingForwarderFactory(apiHandler));
            });
        }
    }

    private sealed class DelegatingForwarderFactory(HttpMessageHandler handler) : IForwarderHttpClientFactory
    {
        public HttpMessageInvoker CreateClient(ForwarderHttpClientContext context) =>
            new(new W3CPropagatingHandler(handler), disposeHandler: false);
    }

    private sealed class W3CPropagatingHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Activity.Current is { } current)
            {
                DistributedContextPropagator.Current.Inject(current, request, static (carrier, key, value) =>
                {
                    if (carrier is HttpRequestMessage msg && !string.IsNullOrWhiteSpace(key) && value is not null)
                    {
                        msg.Headers.TryAddWithoutValidation(key, value);
                    }
                });
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}


internal sealed class ConcurrentActivityCollection : ICollection<Activity>
{
    private readonly ConcurrentQueue<Activity> _queue = new();

    public int Count => _queue.Count;

    public bool IsReadOnly => false;

    public void Add(Activity item) => _queue.Enqueue(item);

    public void Clear()
    {
        while (_queue.TryDequeue(out _))
        {
        }
    }

    public bool Contains(Activity item) => _queue.Contains(item);

    public void CopyTo(Activity[] array, int arrayIndex) => _queue.CopyTo(array, arrayIndex);

    public bool Remove(Activity item) => false;

    public IEnumerator<Activity> GetEnumerator() => _queue.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
