using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Infrastructure;
using Orbit.Modules.Catalog.Infrastructure.Messaging;
using Orbit.Modules.Catalog.Presentation;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Infrastructure;
using Orbit.Modules.Vendors.Presentation;
using Orbit.Modules.Vendors.Presentation.Stores;
using Orbit.Worker.Outbox;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;

using StackExchange.Redis;

using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace Orbit.Modules.Catalog.IntegrationTests.Fixtures;

public sealed record ObservedCatalogEvent(
    string RoutingKey,
    string EventType,
    int Version,
    DateTimeOffset OccurredAt,
    Guid EventId,
    string AggregateId,
    long AggregateVersion,
    string PayloadJson,
    string RawEnvelopeJson);

public sealed class CatalogIntegrationFixture : IAsyncLifetime
{
    private const string ObserverQueueName = "catalog-integration-tests.observer";

    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly PostgreSqlContainer _postgres;
    private readonly RabbitMqContainer _rabbitMq;
    private readonly RedisContainer _redis;
    private readonly ConcurrentQueue<ObservedCatalogEvent> _observedEvents = new();
    private readonly StubInventoryApi _inventoryApi = new();

    private WebApplication? _app;
    private NpgsqlDataSource? _dataSource;
    private ConnectionMultiplexer? _redisMultiplexer;
    private RabbitMqConnectionProvider? _rabbitConnectionProvider;
    private RabbitMqEventPublisher? _rabbitEventPublisher;
    private OutboxBatchProcessor? _outboxBatchProcessor;
    private IChannel? _observerChannel;

    public CatalogIntegrationFixture()
    {
        _postgres = new PostgreSqlBuilder("postgres:18-alpine")
            .WithDatabase("orbit_catalog_test")
            .WithUsername("orbit_admin")
            .WithPassword("orbit_admin_pass")
            .Build();

        _rabbitMq = new RabbitMqBuilder("rabbitmq:4.0-alpine")
            .WithUsername("orbit")
            .WithPassword("orbit_test_pass")
            .Build();

        _redis = new RedisBuilder("redis:7-alpine")
            .Build();
    }

    public string PostgresConnectionString => _postgres.GetConnectionString();

    public string RabbitMqConnectionString => _rabbitMq.GetConnectionString();

    public string RedisConnectionString => _redis.GetConnectionString();

    public IServiceProvider Services => _app!.Services;

    public IReadOnlyCollection<ObservedCatalogEvent> ObservedEvents => [.. _observedEvents];

    public async ValueTask InitializeAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        await Task.WhenAll(
            _postgres.StartAsync(ct),
            _rabbitMq.StartAsync(ct),
            _redis.StartAsync(ct)).ConfigureAwait(false);

        _dataSource = NpgsqlDataSource.Create(PostgresConnectionString);
        _redisMultiplexer = await ConnectionMultiplexer.ConnectAsync(RedisConnectionString).ConfigureAwait(false);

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
            publisherModules: [VendorsModule.ModuleName, CatalogModule.ModuleName, "pricing", "inventory", "reviews"],
            consumerQueues:
            [
                new ConsumerQueueTopology(
                    VendorsModule.ModuleName,
                    CatalogConsumers.VendorsQueueName,
                    [
                        VendorEventTypes.VendorApproved,
                        VendorEventTypes.VendorProfileChanged,
                        VendorEventTypes.VendorSuspended,
                        VendorEventTypes.VendorReinstated
                    ]),
                new ConsumerQueueTopology(
                    "pricing",
                    CatalogConsumers.PricingQueueName,
                    [
                        PricingEventTypes.PriceChanged
                    ]),
                new ConsumerQueueTopology(
                    "inventory",
                    CatalogConsumers.InventoryQueueName,
                    [
                        InventoryEventTypes.StockAdjusted,
                        InventoryEventTypes.ReservationReleased
                    ]),
                new ConsumerQueueTopology(
                    "reviews",
                    CatalogConsumers.ReviewsQueueName,
                    [
                        ReviewEventTypes.ReviewPublished
                    ]),
            ],
            ct).ConfigureAwait(false);

        await InitializeObserverAsync(routingKeyResolver, ct).ConfigureAwait(false);

        _rabbitEventPublisher = new RabbitMqEventPublisher(
            _rabbitConnectionProvider,
            rabbitOptions,
            routingKeyResolver,
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqEventPublisher>.Instance);

        _outboxBatchProcessor = new OutboxBatchProcessor(
            _rabbitEventPublisher,
            new OutboxPublisherOptions { BatchSize = 50 },
            TimeProvider.System,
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

        if (_redisMultiplexer is not null)
        {
            await _redisMultiplexer.DisposeAsync().ConfigureAwait(false);
        }

        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await Task.WhenAll(
            _redis.DisposeAsync().AsTask(),
            _rabbitMq.DisposeAsync().AsTask(),
            _postgres.DisposeAsync().AsTask()).ConfigureAwait(false);
    }

    public HttpClient CreateAnonymousClient() => _app!.GetTestClient();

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

    public async Task<Guid> CreateApprovedStoreAsync(
        Guid ownerUserId,
        Guid adminUserId,
        string businessName,
        CancellationToken ct)
    {
        using HttpClient ownerClient = CreateClient(ownerUserId, "Buyer");
        using HttpClient adminClient = CreateClient(adminUserId, "Admin");

        var submitRequest = new
        {
            businessName,
            businessNameAr = "متجر اختبار",
            documents = new[]
            {
                new { documentType = "CommercialRegistration", fileName = "cr.pdf", storageKey = "docs/cr.pdf", contentType = "application/pdf" },
                new { documentType = "TaxCard", fileName = "tax.pdf", storageKey = "docs/tax.pdf", contentType = "application/pdf" },
                new { documentType = "NationalId", fileName = "nid.jpg", storageKey = "docs/nid.jpg", contentType = "image/jpeg" },
                new { documentType = "BankAccountProof", fileName = "bank.pdf", storageKey = "docs/bank.pdf", contentType = "application/pdf" }
            }
        };

        using HttpResponseMessage submitResponse = await ownerClient.PostAsJsonAsync(
            "/api/v1/vendors/applications",
            submitRequest,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Created, submitResponse.StatusCode);

        SubmitResponse? submitted = await submitResponse.Content.ReadFromJsonAsync<SubmitResponse>(WebJsonOptions, ct).ConfigureAwait(false);
        Assert.NotNull(submitted);

        using HttpResponseMessage approveResponse = await adminClient.PostAsync(
            $"/api/v1/vendors/applications/{submitted.ApplicationId:D}/approve",
            content: null,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);

        ApproveResponse? approved = await approveResponse.Content.ReadFromJsonAsync<ApproveResponse>(WebJsonOptions, ct).ConfigureAwait(false);
        Assert.NotNull(approved);
        return approved.StoreId;
    }

    public async Task<CategoryDto> CreateCategoryAsync(
        Guid adminUserId,
        string slug,
        CancellationToken ct,
        Guid? parentId = null)
    {
        using HttpClient adminClient = CreateClient(adminUserId, "Admin");
        var request = new
        {
            nameAr = "إلكترونيات",
            nameEn = "Electronics",
            slug,
            parentId,
            attributes = new[]
            {
                new
                {
                    key = "brand_origin",
                    labelAr = "بلد المنشأ",
                    labelEn = "Brand Origin",
                    dataType = "Text",
                    isRequired = true,
                    allowedValues = Array.Empty<string>()
                }
            }
        };

        using HttpResponseMessage response = await adminClient.PostAsJsonAsync(
            "/api/v1/catalog/categories",
            request,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        CategoryDto? created = await response.Content.ReadFromJsonAsync<CategoryDto>(WebJsonOptions, ct).ConfigureAwait(false);
        Assert.NotNull(created);
        return created;
    }

    public async Task<ProductSummaryDto> CreateDraftCustomProductAsync(
        Guid storeId,
        Guid ownerUserId,
        Guid categoryId,
        string titleAr,
        string titleEn,
        string descriptionAr,
        string descriptionEn,
        string brand,
        string slug,
        string sku,
        CancellationToken ct)
    {
        using HttpClient ownerClient = CreateClient(ownerUserId, "VendorOwner");

        var draftRequest = new
        {
            categoryId,
            titleAr,
            titleEn,
            slug,
            descriptionAr,
            descriptionEn,
            brand,
            attributes = new Dictionary<string, string> { ["brand_origin"] = "Egypt" },
            variants = new[]
            {
                new
                {
                    sku,
                    titleAr = "قياسي",
                    titleEn = "Standard",
                    attributes = new Dictionary<string, string> { ["color"] = "black" }
                }
            }
        };

        using HttpResponseMessage draftResp = await ownerClient.PostAsJsonAsync(
            $"/api/v1/catalog/stores/{storeId:D}/products",
            draftRequest,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Created, draftResp.StatusCode);

        ProductSummaryDto? draft = await draftResp.Content.ReadFromJsonAsync<ProductSummaryDto>(WebJsonOptions, ct).ConfigureAwait(false);
        Assert.NotNull(draft);
        return draft;
    }

    public async Task<ProductSummaryDto> CreateSubmitAndApproveCustomProductAsync(
        Guid storeId,
        Guid ownerUserId,
        Guid moderatorUserId,
        Guid categoryId,
        string titleAr,
        string titleEn,
        string descriptionAr,
        string descriptionEn,
        string brand,
        string slug,
        string sku,
        CancellationToken ct)
    {
        ProductSummaryDto draft = await CreateDraftCustomProductAsync(
            storeId,
            ownerUserId,
            categoryId,
            titleAr,
            titleEn,
            descriptionAr,
            descriptionEn,
            brand,
            slug,
            sku,
            ct).ConfigureAwait(false);

        using HttpClient ownerClient = CreateClient(ownerUserId, "VendorOwner");
        using HttpClient moderatorClient = CreateClient(moderatorUserId, "Moderator");

        using HttpResponseMessage submitResp = await ownerClient.PostAsync(
            $"/api/v1/catalog/products/{draft.ProductId:D}/submit",
            content: null,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.NoContent, submitResp.StatusCode);

        using HttpResponseMessage approveResp = await moderatorClient.PostAsync(
            $"/api/v1/catalog/products/{draft.ProductId:D}/approve",
            content: null,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.NoContent, approveResp.StatusCode);

        return draft;
    }

    public async Task SetListingFacetMetadataAsync(
        Guid productId,
        long? minPriceMinor,
        string currency,
        decimal ratingAverage,
        int ratingCount,
        CancellationToken ct)
    {
        await using NpgsqlConnection conn = await OpenDbConnectionAsync(ct).ConfigureAwait(false);
        await using NpgsqlCommand cmd = new(
            """
            UPDATE "catalog".products
            SET min_price_minor = @MinPriceMinor,
                currency = @Currency,
                rating_average = @RatingAverage,
                rating_count = @RatingCount
            WHERE id = @ProductId;
            """,
            conn);
        cmd.Parameters.AddWithValue("ProductId", productId);
        cmd.Parameters.AddWithValue("MinPriceMinor", (object?)minPriceMinor ?? DBNull.Value);
        cmd.Parameters.AddWithValue("Currency", currency);
        cmd.Parameters.AddWithValue("RatingAverage", ratingAverage);
        cmd.Parameters.AddWithValue("RatingCount", ratingCount);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<ProductSummaryDto> CreateSubmitAndApproveProductAsync(
        Guid storeId,
        Guid ownerUserId,
        Guid moderatorUserId,
        Guid categoryId,
        string slug,
        string sku,
        CancellationToken ct)
    {
        using HttpClient ownerClient = CreateClient(ownerUserId, "VendorOwner");
        using HttpClient moderatorClient = CreateClient(moderatorUserId, "Moderator");

        var draftRequest = new
        {
            categoryId,
            titleAr = "هاتف ذكي أوربت",
            titleEn = "Orbit Smartphone",
            slug,
            descriptionAr = "وصف المنتج",
            descriptionEn = "Product description",
            brand = "Orbit",
            attributes = new Dictionary<string, string> { ["brand_origin"] = "Egypt" },
            variants = new[]
            {
                new
                {
                    sku,
                    titleAr = "أسود 128 جيجا",
                    titleEn = "Black 128GB",
                    attributes = new Dictionary<string, string> { ["color"] = "black" }
                }
            }
        };

        using HttpResponseMessage draftResp = await ownerClient.PostAsJsonAsync(
            $"/api/v1/catalog/stores/{storeId:D}/products",
            draftRequest,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Created, draftResp.StatusCode);

        ProductSummaryDto? draft = await draftResp.Content.ReadFromJsonAsync<ProductSummaryDto>(WebJsonOptions, ct).ConfigureAwait(false);
        Assert.NotNull(draft);

        using HttpResponseMessage submitResp = await ownerClient.PostAsync(
            $"/api/v1/catalog/products/{draft.ProductId:D}/submit",
            content: null,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.NoContent, submitResp.StatusCode);

        using HttpResponseMessage approveResp = await moderatorClient.PostAsync(
            $"/api/v1/catalog/products/{draft.ProductId:D}/approve",
            content: null,
            ct).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.NoContent, approveResp.StatusCode);

        return draft;
    }

    public Task<int> FlushVendorsOutboxAsync(CancellationToken ct) =>
        FlushOutboxAsync(VendorsModule.ModuleName, VendorsModule.SchemaName, ct);

    public Task<int> FlushCatalogOutboxAsync(CancellationToken ct) =>
        FlushOutboxAsync(CatalogModule.ModuleName, CatalogModule.SchemaName, ct);

    public Task PublishRawEnvelopeToVendorsAsync(
        IntegrationEventEnvelope envelope,
        CancellationToken ct) =>
        PublishRawEnvelopeAsync(VendorsModule.ModuleName, envelope, ct);

    public Task PublishRawEnvelopeToPricingAsync(
        IntegrationEventEnvelope envelope,
        CancellationToken ct) =>
        PublishRawEnvelopeAsync("pricing", envelope, ct);

    public Task PublishRawEnvelopeToInventoryAsync(
        IntegrationEventEnvelope envelope,
        CancellationToken ct) =>
        PublishRawEnvelopeAsync("inventory", envelope, ct);

    public void ConfigureInventoryReservation(
        ReservationDto reservation,
        IReadOnlyList<StockItemDto> stockItems) =>
        _inventoryApi.Configure(reservation, stockItems);

    private async Task PublishRawEnvelopeAsync(
        string publisherModule,
        IntegrationEventEnvelope envelope,
        CancellationToken ct)
    {
        ReadOnlyMemory<byte> body = new SystemTextJsonEnvelopeSerializer().SerializeEnvelope(envelope);
        await using IChannel channel = await _rabbitConnectionProvider!.CreatePublishChannelAsync(ct).ConfigureAwait(false);
        await channel.BasicPublishAsync(
            exchange: $"orbit.{publisherModule}",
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

    public async Task<ObservedCatalogEvent> WaitForObservedEventAsync(
        Func<ObservedCatalogEvent, bool> predicate,
        TimeSpan timeout,
        CancellationToken ct)
    {
        ObservedCatalogEvent? match = null;
        bool found = await PollUntilAsync(
            () =>
            {
                match = _observedEvents.FirstOrDefault(predicate);
                return Task.FromResult(match is not null);
            },
            timeout,
            TimeSpan.FromMilliseconds(50),
            ct).ConfigureAwait(false);

        Assert.True(found, $"Timed out after {timeout.TotalSeconds:F1}s waiting for Catalog RabbitMQ event. Observed: {_observedEvents.Count}");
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

    public async Task WaitForCatalogInboxProcessedAsync(
        Guid eventId,
        TimeSpan timeout,
        CancellationToken ct)
    {
        bool processed = await PollUntilAsync(
            async () =>
            {
                await using NpgsqlConnection conn = await OpenDbConnectionAsync(ct).ConfigureAwait(false);
                await using NpgsqlCommand cmd = new(
                    """SELECT EXISTS (SELECT 1 FROM "catalog".inbox_messages WHERE event_id = @EventId AND processed_at IS NOT NULL);""",
                    conn);
                cmd.Parameters.AddWithValue("EventId", eventId);
                object? result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                return result is true;
            },
            timeout,
            TimeSpan.FromMilliseconds(50),
            ct).ConfigureAwait(false);

        Assert.True(processed, $"Timed out waiting for catalog inbox message '{eventId:D}' to commit.");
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

    private async Task<int> FlushOutboxAsync(string moduleName, string schemaName, CancellationToken ct)
    {
        IDbConnectionFactory connectionFactory = _app!.Services.GetRequiredService<IDbConnectionFactory>();
        OutboxSchemaRegistration registration = new(moduleName, schemaName, connectionFactory);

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

    private WebApplication BuildHostApp()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();

        builder.Services.AddProblemDetails();
        builder.Services.AddOrbitPersistence();
        builder.Services
            .AddAuthentication(TestAuthDefaults.Scheme)
            .AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>(TestAuthDefaults.Scheme, _ => { });
        builder.Services.AddVendorsAuthorization();
        builder.Services.AddCatalogAuthorization();

        builder.Services.AddSingleton<IConnectionMultiplexer>(_redisMultiplexer!);
        builder.Services.AddSingleton<IIdentityApi, StubIdentityApi>();
        builder.Services.AddSingleton<IInventoryApi>(_inventoryApi);
        builder.Services.AddVendorsModule(PostgresConnectionString, builder.Configuration);
        builder.Services.AddCatalogModule(PostgresConnectionString, builder.Configuration);

        builder.Services.AddOrbitRabbitMqPublisher(new RabbitMqOptions
        {
            ConnectionString = RabbitMqConnectionString,
            Mandatory = true
        });
        builder.Services.AddOrbitRabbitMqConsumer(
            new RabbitMqConsumerOptions(),
            registry => registry.RegisterCatalogIntegrationEvents());

        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapVendorsEndpoints();
        app.MapCatalogEndpoints();
        return app;
    }

    private static async Task MigrateSchemasAsync(IServiceProvider services, CancellationToken ct)
    {
        Type vendorsDbContextType = typeof(VendorsModule).Assembly.GetType(
            "Orbit.Modules.Vendors.Infrastructure.Persistence.VendorsDbContext",
            throwOnError: true)!;
        Type catalogDbContextType = typeof(CatalogModule).Assembly.GetType(
            "Orbit.Modules.Catalog.Infrastructure.Persistence.CatalogDbContext",
            throwOnError: true)!;

        using IServiceScope scope = services.CreateScope();
        DbContext vendorsDb = (DbContext)scope.ServiceProvider.GetRequiredService(vendorsDbContextType);
        DbContext catalogDb = (DbContext)scope.ServiceProvider.GetRequiredService(catalogDbContextType);

        await vendorsDb.Database.MigrateAsync(ct).ConfigureAwait(false);
        await catalogDb.Database.MigrateAsync(ct).ConfigureAwait(false);
    }

    private async Task InitializeObserverAsync(DefaultRoutingKeyResolver routingKeyResolver, CancellationToken ct)
    {
        IConnection connection = await _rabbitConnectionProvider!.GetConnectionAsync(ct).ConfigureAwait(false);
        _observerChannel = await connection.CreateChannelAsync(cancellationToken: ct).ConfigureAwait(false);

        string catalogExchange = routingKeyResolver.ResolveExchange(CatalogModule.ModuleName);
        await _observerChannel.QueueDeclareAsync(ObserverQueueName, durable: false, exclusive: false, autoDelete: false, cancellationToken: ct).ConfigureAwait(false);
        await _observerChannel.QueueBindAsync(ObserverQueueName, catalogExchange, "#", cancellationToken: ct).ConfigureAwait(false);

        AsyncEventingBasicConsumer consumer = new(_observerChannel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            string rawJson = Encoding.UTF8.GetString(ea.Body.Span);
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            JsonElement root = doc.RootElement;
            Guid eventId = root.GetProperty("eventId").GetGuid();
            string eventType = root.GetProperty("type").GetString()!;
            int version = root.GetProperty("version").GetInt32();
            DateTimeOffset occurredAt = root.GetProperty("occurredAt").GetDateTimeOffset();
            string aggregateId = root.GetProperty("aggregateId").GetString()!;
            long aggregateVersion = root.GetProperty("aggregateVersion").GetInt64();
            string payloadJson = root.GetProperty("payload").GetString()!;

            _observedEvents.Enqueue(new ObservedCatalogEvent(
                ea.RoutingKey,
                eventType,
                version,
                occurredAt,
                eventId,
                aggregateId,
                aggregateVersion,
                payloadJson,
                rawJson));

            await _observerChannel.BasicAckAsync(ea.DeliveryTag, multiple: false).ConfigureAwait(false);
        };

        await _observerChannel.BasicConsumeAsync(ObserverQueueName, autoAck: false, consumer: consumer, cancellationToken: ct).ConfigureAwait(false);
    }

    private sealed record SubmitResponse(Guid ApplicationId);

    private sealed record ApproveResponse(Guid StoreId);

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

    private sealed class StubIdentityApi : IIdentityApi
    {
        public Task<UserProfileDto?> GetUserProfileAsync(Guid userId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<UserProfileDto?>(new UserProfileDto(
                userId,
                $"kc-{userId:N}",
                $"vendor-{userId:N}@orbit.local",
                null,
                "Test Vendor Owner",
                true,
                "Active",
                DateTimeOffset.UtcNow));
        }

        public Task<bool> IsEmailVerifiedAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<bool> IsUserSuspendedAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task<IReadOnlyList<string>> GetUserRolesAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(["VendorOwner"]);
    }

    private sealed class StubInventoryApi : IInventoryApi
    {
        private readonly ConcurrentDictionary<Guid, ReservationDto> _reservations = new();
        private readonly ConcurrentDictionary<Guid, StockItemDto> _stockBySku = new();

        public void Configure(ReservationDto reservation, IReadOnlyList<StockItemDto> stockItems)
        {
            _reservations[reservation.ReservationId] = reservation;
            foreach (StockItemDto item in stockItems)
            {
                _stockBySku[item.SkuId] = item;
            }
        }

        public Task<StockItemDto?> GetStockAsync(Guid skuId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_stockBySku.TryGetValue(skuId, out StockItemDto? item) ? item : null);
        }

        public Task<IReadOnlyList<StockItemDto>> GetStockBySkuIdsAsync(
            IReadOnlyCollection<Guid> skuIds,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<StockItemDto> items =
            [
                .. skuIds
                    .Select(id => _stockBySku.TryGetValue(id, out StockItemDto? item) ? item : null)
                    .Where(static item => item is not null)
                    .Cast<StockItemDto>(),
            ];
            return Task.FromResult(items);
        }

        public Task<ReserveStockResultDto> ReserveStockAsync(ReserveStockRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ReservationOperationResultDto> CommitReservationAsync(Guid reservationId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ReservationOperationResultDto> ReleaseReservationAsync(Guid reservationId, string reason, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ReservationDto?> GetReservationAsync(Guid reservationId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_reservations.TryGetValue(reservationId, out ReservationDto? reservation) ? reservation : null);
        }
    }
}
