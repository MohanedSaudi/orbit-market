using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Dapper;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Identity.Infrastructure;
using Orbit.Modules.Identity.Infrastructure.Messaging;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Infrastructure;
using Orbit.Modules.Vendors.Presentation;
using Orbit.Modules.Vendors.Presentation.Stores;
using Orbit.Worker.Outbox;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;

using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace Orbit.Modules.Vendors.IntegrationTests.Fixtures;

public sealed record ObservedVendorsEvent(
    string RoutingKey,
    string EventType,
    Guid EventId,
    string AggregateId,
    string PayloadJson,
    string RawEnvelopeJson);

public sealed record RecordedKeycloakRoleGrant(string SubjectId, string RoleName);

public sealed class MutableVendorsTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private long _utcTicks = initialUtcNow.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void SetUtcNow(DateTimeOffset utcNow) => Interlocked.Exchange(ref _utcTicks, utcNow.UtcTicks);
}

public sealed class VendorsIntegrationFixture : IAsyncLifetime
{
    private const string ObserverQueueName = "vendors-integration-tests.observer";

    private readonly PostgreSqlContainer _postgres;
    private readonly RabbitMqContainer _rabbitMq;
    private readonly ConcurrentQueue<ObservedVendorsEvent> _observedEvents = new();
    private readonly ConcurrentQueue<RecordedKeycloakRoleGrant> _keycloakRoleGrants = new();

    private WebApplication? _app;
    private NpgsqlDataSource? _dataSource;
    private RabbitMqConnectionProvider? _rabbitConnectionProvider;
    private RabbitMqEventPublisher? _rabbitEventPublisher;
    private OutboxBatchProcessor? _outboxBatchProcessor;
    private IChannel? _observerChannel;

    public MutableVendorsTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public IServiceProvider Services => _app!.Services;

    public VendorsIntegrationFixture()
    {
        _postgres = new PostgreSqlBuilder("postgres:18-alpine")
            .WithDatabase("orbit_vendors_test")
            .WithUsername("orbit_admin")
            .WithPassword("orbit_admin_pass")
            .Build();

        _rabbitMq = new RabbitMqBuilder("rabbitmq:4.0-alpine")
            .WithUsername("orbit")
            .WithPassword("orbit_test_pass")
            .Build();
    }

    public string PostgresConnectionString => _postgres.GetConnectionString();

    public string RabbitMqConnectionString => _rabbitMq.GetConnectionString();

    public IReadOnlyCollection<RecordedKeycloakRoleGrant> KeycloakRoleGrants => [.. _keycloakRoleGrants];

    public async ValueTask InitializeAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        await Task.WhenAll(
            _postgres.StartAsync(ct),
            _rabbitMq.StartAsync(ct)).ConfigureAwait(false);

        _dataSource = NpgsqlDataSource.Create(PostgresConnectionString);

        RabbitMqOptions rabbitOptions = new()
        {
            ConnectionString = RabbitMqConnectionString,
            Mandatory = true
        };

        _rabbitConnectionProvider = new RabbitMqConnectionProvider(
            rabbitOptions,
            NullLogger<RabbitMqConnectionProvider>.Instance);

        DefaultRoutingKeyResolver routingKeyResolver = new();
        RabbitMqTopologyInitializer topologyInitializer = new(
            _rabbitConnectionProvider,
            rabbitOptions,
            routingKeyResolver,
            NullLogger<RabbitMqTopologyInitializer>.Instance);

        await topologyInitializer.InitializeAsync(
            publisherModules: [VendorsModule.ModuleName, IdentityModule.ModuleName],
            consumerQueues:
            [
                new ConsumerQueueTopology(
                    VendorsModule.ModuleName,
                    IdentityConsumers.VendorsQueueName,
                    [VendorEventTypes.VendorApproved, VendorEventTypes.StaffInvited]),
            ],
            ct).ConfigureAwait(false);

        await InitializeObserverAsync(routingKeyResolver, ct).ConfigureAwait(false);

        _rabbitEventPublisher = new RabbitMqEventPublisher(
            _rabbitConnectionProvider,
            rabbitOptions,
            routingKeyResolver,
            new SystemTextJsonEnvelopeSerializer(),
            Clock,
            NullLogger<RabbitMqEventPublisher>.Instance);

        _outboxBatchProcessor = new OutboxBatchProcessor(
            _rabbitEventPublisher,
            new OutboxPublisherOptions { BatchSize = 50 },
            Clock,
            NullLogger<OutboxBatchProcessor>.Instance);

        _app = BuildHostApp();
        await MigrateSchemasAsync(_app.Services, ct).ConfigureAwait(false);
        await _app.StartAsync(ct).ConfigureAwait(false);

        RabbitMqConsumerHost consumerHost = _app.Services
            .GetServices<IHostedService>()
            .OfType<RabbitMqConsumerHost>()
            .Single();
        await consumerHost.WaitUntilReadyAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_observerChannel is not null)
        {
            await _observerChannel.DisposeAsync().ConfigureAwait(false);
        }

        if (_app is not null)
        {
            await _app.StopAsync().ConfigureAwait(false);
            await _app.DisposeAsync().ConfigureAwait(false);
        }

        if (_rabbitEventPublisher is not null)
        {
            await _rabbitEventPublisher.DisposeAsync().ConfigureAwait(false);
        }

        if (_rabbitConnectionProvider is not null)
        {
            await _rabbitConnectionProvider.DisposeAsync().ConfigureAwait(false);
        }

        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await Task.WhenAll(
            _rabbitMq.DisposeAsync().AsTask(),
            _postgres.DisposeAsync().AsTask()).ConfigureAwait(false);
    }

    public HttpClient CreateClient(Guid userId, params string[] roles)
    {
        HttpClient client = _app!.GetTestClient();
        client.DefaultRequestHeaders.Add(TestAuthDefaults.UserIdHeader, userId.ToString("D"));
        if (roles.Length > 0)
        {
            client.DefaultRequestHeaders.Add(TestAuthDefaults.RolesHeader, string.Join(',', roles));
        }

        return client;
    }

    public async Task<NpgsqlConnection> OpenDbConnectionAsync(CancellationToken ct) =>
        await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);

    public string BuildRoleConnectionString(string roleName, string password)
    {
        NpgsqlConnectionStringBuilder builder = new(PostgresConnectionString)
        {
            Username = roleName,
            Password = password,
            Pooling = false
        };

        return builder.ConnectionString;
    }

    public async Task<(Guid UserId, string SubjectId, string Email)> SeedIdentityUserAsync(
        string emailPrefix,
        CancellationToken ct)
    {
        Guid userId = Guid.CreateVersion7();
        string subjectId = $"kc-{userId:N}";
        string email = $"{emailPrefix}-{userId:N}@orbit.local";
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await using NpgsqlConnection conn = await OpenDbConnectionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO "identity".user_profiles
                    (id, keycloak_subject_id, email, display_name, email_verified, email_verified_at, status, created_at)
                VALUES
                    (@Id, @SubjectId, @Email, @DisplayName, true, @Now, 'Active', @Now);
                """,
                new { Id = userId, SubjectId = subjectId, Email = email, DisplayName = emailPrefix, Now = now },
                cancellationToken: ct)).ConfigureAwait(false);

        return (userId, subjectId, email);
    }

    public async Task<int> FlushVendorsOutboxAsync(CancellationToken ct)
    {
        IDbConnectionFactory connectionFactory = _app!.Services.GetRequiredService<IDbConnectionFactory>();
        OutboxSchemaRegistration registration = new(VendorsModule.ModuleName, VendorsModule.SchemaName, connectionFactory);

        int totalPublished = 0;
        while (true)
        {
            OutboxBatchResult result = await _outboxBatchProcessor!
                .ProcessBatchAsync(registration, ct)
                .ConfigureAwait(false);
            totalPublished += result.PublishedCount;
            if (result.FetchedCount == 0)
            {
                break;
            }
        }

        return totalPublished;
    }

    public async Task PublishRawEnvelopeToVendorsAsync(
        IntegrationEventEnvelope envelope,
        CancellationToken ct)
    {
        ReadOnlyMemory<byte> body = new SystemTextJsonEnvelopeSerializer().SerializeEnvelope(envelope);
        await using IChannel channel = await _rabbitConnectionProvider!.CreatePublishChannelAsync(ct).ConfigureAwait(false);
        await channel.BasicPublishAsync(
            exchange: $"orbit.{VendorsModule.ModuleName}",
            routingKey: envelope.Type,
            mandatory: true,
            basicProperties: new BasicProperties
            {
                DeliveryMode = DeliveryModes.Persistent,
                MessageId = envelope.EventId.ToString("D")
            },
            body: body,
            cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<ObservedVendorsEvent> WaitForObservedEventAsync(
        Func<ObservedVendorsEvent, bool> predicate,
        TimeSpan timeout,
        CancellationToken ct)
    {
        ObservedVendorsEvent? match = null;
        bool found = await PollUntilAsync(
            () =>
            {
                match = _observedEvents.FirstOrDefault(predicate);
                return Task.FromResult(match is not null);
            },
            timeout,
            TimeSpan.FromMilliseconds(50),
            ct).ConfigureAwait(false);

        Assert.True(found, $"Timed out after {timeout.TotalSeconds:F1}s waiting for Vendors RabbitMQ event. Observed: {_observedEvents.Count}");
        return match!;
    }

    public async Task WaitForQueueDrainedAsync(
        string queueName,
        TimeSpan timeout,
        CancellationToken ct)
    {
        bool drained = await PollUntilAsync(
            async () =>
            {
                IConnection connection = await _rabbitConnectionProvider!.GetConnectionAsync(ct).ConfigureAwait(false);
                await using IChannel channel = await connection.CreateChannelAsync(cancellationToken: ct).ConfigureAwait(false);
                uint count = await channel.MessageCountAsync(queueName, ct).ConfigureAwait(false);
                return count == 0;
            },
            timeout,
            TimeSpan.FromMilliseconds(50),
            ct).ConfigureAwait(false);

        Assert.True(drained, $"Timed out waiting for queue '{queueName}' to drain.");
    }

    public static async Task<bool> PollUntilAsync(
        Func<Task<bool>> condition,
        TimeSpan timeout,
        TimeSpan interval,
        CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (await condition().ConfigureAwait(false))
            {
                return true;
            }

            TimeSpan remaining = timeout - sw.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            await Task.Delay(remaining < interval ? remaining : interval, ct).ConfigureAwait(false);
        }

        return await condition().ConfigureAwait(false);
    }

    private WebApplication BuildHostApp()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();

        Dictionary<string, string?> configValues = new()
        {
            ["Identity:Keycloak:BaseUrl"] = "http://keycloak.orbit.test",
            ["Identity:Keycloak:Realm"] = "orbit",
            ["Identity:Keycloak:AdminClientId"] = "orbit-identity-admin",
            ["Identity:Keycloak:AdminClientSecret"] = "integration-secret",
            ["Identity:Keycloak:AdminRetryCount"] = "0",
            ["Identity:Keycloak:AdminRequestTimeout"] = "00:00:05"
        };
        builder.Configuration.AddInMemoryCollection(configValues);

        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddProblemDetails();
        builder.Services.AddOrbitPersistence();
        builder.Services
            .AddAuthentication(TestAuthDefaults.Scheme)
            .AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>(TestAuthDefaults.Scheme, _ => { });
        builder.Services.AddVendorsAuthorization();

        builder.Services.AddVendorsModule(PostgresConnectionString, builder.Configuration);
        builder.Services.AddIdentityModule(PostgresConnectionString, builder.Configuration);

        builder.Services.ConfigureAll<HttpClientFactoryOptions>(options =>
            options.HttpMessageHandlerBuilderActions.Add(httpBuilder =>
            {
                if (string.Equals(httpBuilder.Name, "KeycloakAdminClient", StringComparison.Ordinal))
                {
                    httpBuilder.PrimaryHandler = new FakeKeycloakAdminHttpHandler(_keycloakRoleGrants);
                }
            }));

        builder.Services.AddOrbitRabbitMqPublisher(new RabbitMqOptions
        {
            ConnectionString = RabbitMqConnectionString,
            Mandatory = true
        });
        builder.Services.AddOrbitRabbitMqConsumer(
            new RabbitMqConsumerOptions(),
            registry => registry.RegisterIdentityIntegrationEvents());

        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapVendorsEndpoints();
        return app;
    }

    private static async Task MigrateSchemasAsync(IServiceProvider services, CancellationToken ct)
    {
        Type vendorsDbContextType = typeof(VendorsModule).Assembly.GetType(
            "Orbit.Modules.Vendors.Infrastructure.Persistence.VendorsDbContext",
            throwOnError: true)!;
        Type identityDbContextType = typeof(IdentityModule).Assembly.GetType(
            "Orbit.Modules.Identity.Infrastructure.Persistence.IdentityDbContext",
            throwOnError: true)!;

        using IServiceScope scope = services.CreateScope();
        DbContext vendorsDb = (DbContext)scope.ServiceProvider.GetRequiredService(vendorsDbContextType);
        DbContext identityDb = (DbContext)scope.ServiceProvider.GetRequiredService(identityDbContextType);

        await vendorsDb.Database.MigrateAsync(ct).ConfigureAwait(false);
        await identityDb.Database.MigrateAsync(ct).ConfigureAwait(false);
    }

    private async Task InitializeObserverAsync(DefaultRoutingKeyResolver routingKeyResolver, CancellationToken ct)
    {
        IConnection connection = await _rabbitConnectionProvider!.GetConnectionAsync(ct).ConfigureAwait(false);
        _observerChannel = await connection.CreateChannelAsync(cancellationToken: ct).ConfigureAwait(false);

        string exchange = routingKeyResolver.ResolveExchange(VendorsModule.ModuleName);
        await _observerChannel.QueueDeclareAsync(ObserverQueueName, durable: false, exclusive: false, autoDelete: false, cancellationToken: ct).ConfigureAwait(false);
        await _observerChannel.QueueBindAsync(ObserverQueueName, exchange, "#", cancellationToken: ct).ConfigureAwait(false);

        AsyncEventingBasicConsumer consumer = new(_observerChannel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            string rawJson = Encoding.UTF8.GetString(ea.Body.Span);
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            JsonElement root = doc.RootElement;
            Guid eventId = root.GetProperty("eventId").GetGuid();
            string eventType = root.GetProperty("type").GetString()!;
            string aggregateId = root.GetProperty("aggregateId").GetString()!;
            string payloadJson = root.GetProperty("payload").GetString()!;

            _observedEvents.Enqueue(new ObservedVendorsEvent(
                ea.RoutingKey,
                eventType,
                eventId,
                aggregateId,
                payloadJson,
                rawJson));

            await _observerChannel.BasicAckAsync(ea.DeliveryTag, multiple: false).ConfigureAwait(false);
        };

        await _observerChannel.BasicConsumeAsync(ObserverQueueName, autoAck: false, consumer: consumer, cancellationToken: ct).ConfigureAwait(false);
    }

    private static class TestAuthDefaults
    {
        public const string Scheme = "TestHeaderAuth";
        public const string UserIdHeader = "X-Test-User-Id";
        public const string RolesHeader = "X-Test-Roles";
    }

    private sealed class TestHeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(TestAuthDefaults.UserIdHeader, out var rawUserId) ||
                string.IsNullOrWhiteSpace(rawUserId))
            {
                return Task.FromResult(AuthenticateResult.Fail("Missing X-Test-User-Id header."));
            }

            string userId = rawUserId.ToString().Trim();
            List<Claim> claims =
            [
                new("user_id", userId),
                new("sub", userId),
                new(ClaimTypes.NameIdentifier, userId)
            ];

            if (Request.Headers.TryGetValue(TestAuthDefaults.RolesHeader, out var rawRoles))
            {
                foreach (string role in rawRoles.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    claims.Add(new Claim(ClaimTypes.Role, role));
                }
            }

            ClaimsIdentity identity = new(claims, TestAuthDefaults.Scheme);
            AuthenticationTicket ticket = new(new ClaimsPrincipal(identity), TestAuthDefaults.Scheme);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }

    private sealed class FakeKeycloakAdminHttpHandler(
        ConcurrentQueue<RecordedKeycloakRoleGrant> recordedGrants) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string path = request.RequestUri?.AbsolutePath ?? string.Empty;

            if (request.Method == HttpMethod.Post &&
                path.EndsWith("/protocol/openid-connect/token", StringComparison.Ordinal))
            {
                string tokenJson = """{"access_token":"test-kc-admin-token","expires_in":300,"token_type":"Bearer"}""";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(tokenJson, Encoding.UTF8, "application/json")
                };
            }

            if (request.Method == HttpMethod.Get &&
                path.Contains("/admin/realms/orbit/roles/", StringComparison.Ordinal))
            {
                string roleName = Uri.UnescapeDataString(path[(path.LastIndexOf('/') + 1)..]);
                string roleJson = JsonSerializer.Serialize(new { id = $"role-{roleName}", name = roleName });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(roleJson, Encoding.UTF8, "application/json")
                };
            }

            if (request.Method == HttpMethod.Post &&
                path.EndsWith("/role-mappings/realm", StringComparison.Ordinal))
            {
                string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                int usersIdx = Array.IndexOf(segments, "users");
                string subjectId = usersIdx >= 0 && usersIdx + 1 < segments.Length
                    ? Uri.UnescapeDataString(segments[usersIdx + 1])
                    : string.Empty;

                string body = request.Content is not null
                    ? await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
                    : "[]";
                using JsonDocument doc = JsonDocument.Parse(body);
                foreach (JsonElement item in doc.RootElement.EnumerateArray())
                {
                    string roleName = item.GetProperty("name").GetString()!;
                    recordedGrants.Enqueue(new RecordedKeycloakRoleGrant(subjectId, roleName));
                }

                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}
