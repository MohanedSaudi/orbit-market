using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Dapper;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Fulfillment.Infrastructure;
using Orbit.Modules.Fulfillment.Presentation;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Infrastructure;
using Orbit.Modules.Inventory.Presentation;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Infrastructure;
using Orbit.Modules.Ordering.Infrastructure.Messaging;
using Orbit.Modules.Ordering.Presentation;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.Presentation;
using Orbit.Modules.Pricing.Infrastructure;
using Orbit.Modules.Pricing.Presentation;
using Orbit.Modules.Vendors.Infrastructure;
using Orbit.Modules.Vendors.Presentation;
using Orbit.Modules.Vendors.Presentation.Stores;
using Orbit.Worker.Outbox;

using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace Orbit.EndToEnd.IntegrationTests.Fixtures;

[CollectionDefinition(Name)]
public sealed class OrderToEscrowEndToEndSuite : ICollectionFixture<OrderToEscrowEndToEndFixture>
{
    public const string Name = "Order To Escrow End-To-End";
}

public sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private long _utcTicks = initialUtcNow.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void SetUtcNow(DateTimeOffset utcNow) => Interlocked.Exchange(ref _utcTicks, utcNow.UtcTicks);

    public void Advance(TimeSpan delta) => Interlocked.Add(ref _utcTicks, delta.Ticks);
}

public sealed class OrderToEscrowEndToEndFixture : IAsyncLifetime
{
    private const string WebhookSecret = "orbit-e2e-webhook-secret-2026";
    private static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly string[] OutboxModules = ["vendors", "inventory", "pricing", "ordering", "fulfillment", "payments"];
    private static readonly string[] MandatoryDocTypes = ["CommercialRegistration", "TaxCard", "NationalId", "BankAccountProof"];

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("orbit_e2e_test").WithUsername("orbit_admin").WithPassword("orbit_admin_pass").Build();
    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4.0-alpine")
        .WithUsername("orbit").WithPassword("orbit_test_pass").Build();

    private WebApplication? _app;
    private HttpClient? _client;
    private NpgsqlDataSource? _dataSource;
    private OutboxBatchProcessor? _outboxProcessor;
    private OutboxSchemaRegistration[] _outboxSchemas = [];

    public MutableTimeProvider Clock { get; } = new(BaseUtcNow);

    public IServiceProvider Services => _app!.Services;

    public AsyncServiceScope CreateScope() => _app!.Services.CreateAsyncScope();

    public async ValueTask InitializeAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await Task.WhenAll(_postgres.StartAsync(ct), _rabbitMq.StartAsync(ct)).ConfigureAwait(false);
        string pgCs = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { MaxPoolSize = 50, Timeout = 30 }.ConnectionString;
        _dataSource = NpgsqlDataSource.Create(pgCs);

        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Payments:Paymob:WebhookHmacSecret"] = WebhookSecret,
            ["Payments:Paymob:EnableCardAuthThenCapture"] = "true",
            ["Fulfillment:Bosta:WebhookHmacSecret"] = WebhookSecret,
            ["Fulfillment:Aramex:WebhookHmacSecret"] = WebhookSecret,
        }).Build();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddLogging();
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddSingleton<IIdentityApi, FakeIdentityApi>();
        builder.Services.AddOrbitPersistence();
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { });
        builder.Services.AddVendorsAuthorization().AddOrderingAuthorization().AddFulfillmentAuthorization().AddPaymentsAuthorization();
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(InventoryPolicies.Authenticated, p => p.RequireAuthenticatedUser())
            .AddPolicy(PricingPolicies.Authenticated, p => p.RequireAuthenticatedUser());

        builder.Services.AddVendorsModule(pgCs, config).AddInventoryModule(pgCs, config).AddPricingModule(pgCs, config)
            .AddPaymentsModule(pgCs, config).AddOrderingModule(pgCs).AddOrderingConsumers().AddFulfillmentModule(pgCs, config);

        builder.Services.AddOrbitRabbitMqPublisher(new RabbitMqOptions { ConnectionString = _rabbitMq.GetConnectionString(), Mandatory = false });
        builder.Services.AddOrbitRabbitMqConsumer(new RabbitMqConsumerOptions(), RegisterConsumedEvents);
        builder.Services.AddSingleton(new OutboxPublisherOptions());
        builder.Services.AddSingleton<OutboxBatchProcessor>();

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapVendorsEndpoints();
        _app.MapInventoryEndpoints();
        _app.MapPricingEndpoints();
        _app.MapOrderingEndpoints();
        _app.MapFulfillmentEndpoints();
        _app.MapPaymentsEndpoints();

        await MigrateAllModulesAsync(_app.Services, ct).ConfigureAwait(false);
        await InitializeRabbitTopologyAsync(_app.Services, ct).ConfigureAwait(false);
        await _app.StartAsync(ct).ConfigureAwait(false);
        await _app.Services.GetServices<IHostedService>().OfType<RabbitMqConsumerHost>().Single().WaitUntilReadyAsync(ct).ConfigureAwait(false);

        IDbConnectionFactory connFactory = _app.Services.GetRequiredService<IDbConnectionFactory>();
        _outboxProcessor = _app.Services.GetRequiredService<OutboxBatchProcessor>();
        _outboxSchemas = [.. OutboxModules.Select(m => new OutboxSchemaRegistration(m, m, connFactory))];
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await _app.DisposeAsync().ConfigureAwait(false);
        }

        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _rabbitMq.DisposeAsync().AsTask()).ConfigureAwait(false);
    }

    public async Task ResetAsync(CancellationToken ct)
    {
        Clock.SetUtcNow(BaseUtcNow);
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        List<(string Schema, string Table)> tables = [.. await conn.QueryAsync<(string, string)>(new CommandDefinition(
            "SELECT schemaname, tablename FROM pg_tables WHERE schemaname = ANY(@Schemas) AND tablename <> '__ef_migrations_history' ORDER BY schemaname, tablename;",
            new { Schemas = OutboxModules }, cancellationToken: ct)).ConfigureAwait(false)];
        if (tables.Count == 0)
        {
            return;
        }

        string sql = "TRUNCATE TABLE " + string.Join(", ", tables.Select(t => $"\"{t.Schema}\".\"{t.Table}\"")) + " RESTART IDENTITY CASCADE;";
        const int maxAttempts = 5;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await conn.ExecuteAsync(new CommandDefinition(sql, cancellationToken: ct)).ConfigureAwait(false);
                return;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DeadlockDetected && attempt < maxAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt), ct).ConfigureAwait(false);
            }
        }
    }

    public async Task<Guid> CreateApprovedStoreAsync(Guid ownerUserId, string businessName, CancellationToken ct)
    {
        object[] docs = [.. MandatoryDocTypes.Select(t => (object)new { documentType = t, fileName = $"{t}.pdf", storageKey = $"kyc/{ownerUserId:N}/{t}.pdf", contentType = "application/pdf" })];
        JsonElement app = await SendJsonAsync(HttpMethod.Post, "/api/v1/vendors/applications", ownerUserId, new { businessName, businessNameAr = businessName, documents = docs }, HttpStatusCode.Created, ct: ct).ConfigureAwait(false);
        JsonElement approved = await SendJsonAsync(HttpMethod.Post, $"/api/v1/vendors/applications/{app.GetProperty("applicationId").GetGuid():D}/approve", Guid.CreateVersion7(), null, HttpStatusCode.OK, role: "Admin", ct: ct).ConfigureAwait(false);
        return approved.GetProperty("storeId").GetGuid();
    }

    public async Task<Guid> PublishStockAndPriceSkuAsync(Guid vendorUserId, Guid storeId, string skuCode, int initialStock, long unitPriceMinorUnits, CancellationToken ct)
    {
        Guid skuId = Guid.CreateVersion7();
        ProductPublishedIntegrationEvent evt = new(Guid.CreateVersion7(), Clock.GetUtcNow(), Guid.CreateVersion7(), storeId, Guid.CreateVersion7(), skuCode, skuCode, [new PublishedVariantItem(skuId, skuCode, skuCode, skuCode)]);
        IntegrationEventEnvelope env = IntegrationEventEnvelope.Create(evt.EventId, CatalogEventTypes.ProductPublished, 1, evt.OccurredAt, null, null, null, evt.ProductId.ToString("D"), 1, JsonSerializer.Serialize(evt));
        await _app!.Services.GetRequiredService<IPublishEndpoint>().PublishEnvelopeAsync(env, "catalog", CatalogEventTypes.ProductPublished, ct).ConfigureAwait(false);

        StockItemDto? stock = null;
        await WaitUntilAsync(async () =>
        {
            await using AsyncServiceScope s = CreateScope();
            stock = await s.ServiceProvider.GetRequiredService<IInventoryApi>().GetStockAsync(skuId, ct).ConfigureAwait(false);
            return stock is not null;
        }, ct).ConfigureAwait(false);

        await SendJsonAsync(HttpMethod.Post, $"/api/v1/inventory/stock-items/{stock!.StockItemId:D}/adjustments", vendorUserId, new { delta = initialStock, reason = "InitialStock", reference = "e2e-seed" }, HttpStatusCode.OK, ct: ct).ConfigureAwait(false);
        await WaitUntilAsync(async () =>
        {
            using HttpResponseMessage res = await SendRawAsync(HttpMethod.Put, $"/api/v1/pricing/skus/{skuId:D}/price", vendorUserId, new { unitPriceMinorUnits, currencyCode = "EGP" }, ct: ct).ConfigureAwait(false);
            return res.StatusCode == HttpStatusCode.OK;
        }, ct).ConfigureAwait(false);
        return skuId;
    }

    public async Task<JsonElement> SendJsonAsync(HttpMethod method, string path, Guid userId, object? body = null, HttpStatusCode expected = HttpStatusCode.OK, string? role = null, string? idempotencyKey = null, CancellationToken ct = default)
    {
        (HttpStatusCode statusCode, JsonElement parsed, string raw) = await SendJsonWithStatusAsync(method, path, userId, body, role, idempotencyKey, ct).ConfigureAwait(false);
        Assert.True(statusCode == expected, $"{method} {path} expected {(int)expected} but got {(int)statusCode}: {raw}");
        return parsed;
    }

    public async Task<(HttpStatusCode StatusCode, JsonElement Body, string Raw)> SendJsonWithStatusAsync(HttpMethod method, string path, Guid userId, object? body = null, string? role = null, string? idempotencyKey = null, CancellationToken ct = default)
    {
        using HttpResponseMessage response = await SendRawAsync(method, path, userId, body, role, idempotencyKey, ct).ConfigureAwait(false);
        string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return (response.StatusCode, string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone(), text);
    }

    public Task PublishIntegrationEventAsync<T>(string publisherModule, string eventType, Guid eventId, Guid aggregateId, T payload, CancellationToken ct) =>
        _app!.Services.GetRequiredService<IPublishEndpoint>().PublishEnvelopeAsync(
            IntegrationEventEnvelope.Create(eventId, eventType, 1, Clock.GetUtcNow(), null, null, null, aggregateId.ToString("D"), 1, JsonSerializer.Serialize(payload)),
            publisherModule, eventType, ct);

    public async Task<T> QueryScalarAsync<T>(string sql, object? param, CancellationToken ct)
    {
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        return (await conn.ExecuteScalarAsync<T>(new CommandDefinition(sql, param, cancellationToken: ct)).ConfigureAwait(false))!;
    }

    public async Task<Guid> WaitForReturnShipmentIdAsync(Guid subOrderId, CancellationToken ct)
    {
        Guid shipmentId = Guid.Empty;
        await WaitUntilAsync(async () => (shipmentId = await QueryScalarAsync<Guid>("SELECT id FROM fulfillment.shipments WHERE sub_order_id = @SubOrderId AND direction = 'Return' LIMIT 1;", new { SubOrderId = subOrderId }, ct).ConfigureAwait(false)) != Guid.Empty, ct).ConfigureAwait(false);
        return shipmentId;
    }

    public Task WaitForInboxMessageAsync(string schema, Guid eventId, CancellationToken ct) =>
        WaitUntilAsync(async () => await QueryScalarAsync<int>($"SELECT COUNT(*) FROM \"{schema}\".inbox_messages WHERE event_id = @EventId;", new { EventId = eventId }, ct).ConfigureAwait(false) == 1, ct);

    public async Task RecordManualVendorPayoutAsync(Guid storeId, long amountMinorUnits, string currencyCode, string idempotencyKey, CancellationToken ct)
    {
        string code = currencyCode.Trim().ToUpperInvariant();
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            """
            WITH entry AS (
                INSERT INTO payments.journal_entries (id, reference_type, reference_id, idempotency_key, description, currency_code, posted_at)
                VALUES (@EntryId, 'PayoutSent', @RefId, @Key, 'Manual vendor payout settled', @Currency, @Now)
                RETURNING id
            )
            INSERT INTO payments.journal_lines (id, journal_entry_id, ledger_account_id, debit_minor_units, credit_minor_units, currency_code, memo)
            SELECT @DebitLineId, entry.id, v.id, @Amount, 0, @Currency, 'Vendor payout debit'
            FROM entry, payments.ledger_accounts v WHERE v.code = @VendorCode
            UNION ALL
            SELECT @CreditLineId, entry.id, c.id, 0, @Amount, @Currency, 'Platform cash payout'
            FROM entry, payments.ledger_accounts c WHERE c.code = @CashCode;
            """,
            new { EntryId = Guid.CreateVersion7(), DebitLineId = Guid.CreateVersion7(), CreditLineId = Guid.CreateVersion7(), RefId = storeId.ToString("D"), Key = idempotencyKey, Currency = code, Now = Clock.GetUtcNow(), Amount = amountMinorUnits, VendorCode = $"LIABILITY:VENDOR_PAYABLE:{storeId:N}:{code}".ToUpperInvariant(), CashCode = $"ASSET:PLATFORM_CASH:{code}" },
            tx, cancellationToken: ct)).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    public Task PostPaymobWebhookAsync(string eventId, string type, Guid paymentIntentId, string txId, long amountMinorUnits, CancellationToken ct) =>
        PostSignedWebhookAsync(
            "/api/v1/payments/webhooks/provider",
            $$$"""{"event_id":"{{{eventId}}}","type":"{{{type}}}","obj":{"id":"{{{txId}}}","special_reference":"{{{paymentIntentId:D}}}","amount_cents":{{{amountMinorUnits}}},"currency":"EGP"}}""",
            "X-Paymob-Timestamp",
            "X-Paymob-Signature",
            useSha512: true,
            ct);

    public Task PostCourierDeliveredWebhookAsync(string carrierCode, string eventId, string trackingNumber, CancellationToken ct)
    {
        string prefix = carrierCode.Equals("ARAMEX", StringComparison.OrdinalIgnoreCase) ? "X-Aramex" : "X-Bosta";
        return PostSignedWebhookAsync(
            $"/api/v1/fulfillment/webhooks/courier/{carrierCode}",
            $$$"""{"eventId":"{{{eventId}}}","trackingNumber":"{{{trackingNumber}}}","status":"DELIVERED","location":"Cairo"}""",
            $"{prefix}-Timestamp",
            $"{prefix}-Signature",
            useSha512: false,
            ct);
    }

    public async Task<IReadOnlyList<JsonElement>> WaitForBuyerOrdersAsync(Guid buyerId, int expectedCount, CancellationToken ct)
    {
        List<JsonElement> orders = [];
        await WaitUntilAsync(async () =>
        {
            JsonElement res = await SendJsonAsync(HttpMethod.Get, "/api/v1/ordering/orders", buyerId, ct: ct).ConfigureAwait(false);
            orders = [.. res.GetProperty("orders").EnumerateArray().Select(e => e.Clone())];
            return orders.Count == expectedCount;
        }, ct).ConfigureAwait(false);
        return orders;
    }

    public Task WaitForPendingShipmentsAsync(int expectedCount, CancellationToken ct) =>
        WaitUntilAsync(async () =>
        {
            await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
            return await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM fulfillment.pending_shipments;", cancellationToken: ct)).ConfigureAwait(false) == expectedCount;
        }, ct);

    public Task WaitForSubOrdersStatusAsync(Guid[] subOrderIds, string status, CancellationToken ct) =>
        WaitUntilAsync(async () =>
        {
            await using AsyncServiceScope s = CreateScope();
            IOrderingApi api = s.ServiceProvider.GetRequiredService<IOrderingApi>();
            foreach (Guid id in subOrderIds)
            {
                if (!string.Equals((await api.GetSubOrderSummaryAsync(id, ct).ConfigureAwait(false))?.Status, status, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }, ct);

    public Task WaitForPaymentStatusAsync(Guid paymentIntentId, string status, CancellationToken ct) =>
        WaitUntilAsync(async () =>
        {
            await using AsyncServiceScope s = CreateScope();
            return string.Equals((await s.ServiceProvider.GetRequiredService<IPaymentsApi>().GetPaymentIntentAsync(paymentIntentId, ct).ConfigureAwait(false))?.Status, status, StringComparison.Ordinal);
        }, ct);

    public async Task<int> CountUnprocessedOrQuarantinedOutboxRowsAsync(CancellationToken ct)
    {
        await DrainOutboxesAsync(ct).ConfigureAwait(false);
        int total = 0;
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        foreach (string schema in OutboxModules)
        {
            total += await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                $"SELECT COUNT(*) FROM \"{schema}\".outbox_messages WHERE processed_at IS NULL OR quarantined_at IS NOT NULL;", cancellationToken: ct)).ConfigureAwait(false);
        }

        return total;
    }

    private static readonly TimeSpan AsyncSettleTimeout = TimeSpan.FromSeconds(20);

    public async Task WaitUntilAsync(Func<Task<bool>> predicate, CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        while (sw.Elapsed < AsyncSettleTimeout)
        {
            await DrainOutboxesAsync(ct).ConfigureAwait(false);
            if (await predicate().ConfigureAwait(false))
            {
                return;
            }

            await Task.Delay(50, ct).ConfigureAwait(false);
        }

        Assert.Fail("Timed out waiting for asynchronous cross-module condition to settle.");
    }

    private async Task PostSignedWebhookAsync(string path, string body, string tsHeader, string sigHeader, bool useSha512, CancellationToken ct)
    {
        string ts = Clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        byte[] key = Encoding.UTF8.GetBytes(WebhookSecret);
        byte[] payload = Encoding.UTF8.GetBytes($"{ts}.{body}");
        string sig = useSha512
            ? "sha512=" + Convert.ToHexStringLower(HMACSHA512.HashData(key, payload))
            : "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(key, payload));
        using HttpRequestMessage req = new(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        req.Headers.Add(tsHeader, ts);
        req.Headers.Add(sigHeader, sig);
        using HttpResponseMessage res = await _client!.SendAsync(req, ct).ConfigureAwait(false);
        string text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"POST {path} returned {(int)res.StatusCode}: {text}");
    }

    private async Task DrainOutboxesAsync(CancellationToken ct)
    {
        foreach (OutboxSchemaRegistration reg in _outboxSchemas)
        {
            OutboxBatchResult res = await _outboxProcessor!.ProcessBatchAsync(reg, ct).ConfigureAwait(false);
            Assert.False(res.BrokerFailureOccurred, $"Broker failure draining {reg.Schema} outbox.");
            Assert.Equal(0, res.QuarantinedCount);
        }
    }

    private Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string path, Guid userId, object? body = null, string? role = null, string? idempotencyKey = null, CancellationToken ct = default)
    {
        HttpRequestMessage req = new(method, path);
        req.Headers.Add("X-Test-UserId", userId.ToString("D"));
        if (!string.IsNullOrEmpty(role)) { req.Headers.Add("X-Test-Role", role); }
        if (!string.IsNullOrEmpty(idempotencyKey)) { req.Headers.Add("Idempotency-Key", idempotencyKey); }
        if (body is not null) { req.Content = JsonContent.Create(body); }
        return _client!.SendAsync(req, ct);
    }

    private static async Task MigrateAllModulesAsync(IServiceProvider sp, CancellationToken ct)
    {
        Type[] dbContextTypes =
        [
            typeof(VendorsModule).Assembly.GetType("Orbit.Modules.Vendors.Infrastructure.Persistence.VendorsDbContext", true)!,
            typeof(InventoryModule).Assembly.GetType("Orbit.Modules.Inventory.Infrastructure.Persistence.InventoryDbContext", true)!,
            typeof(PricingModule).Assembly.GetType("Orbit.Modules.Pricing.Infrastructure.Persistence.PricingDbContext", true)!,
            typeof(PaymentsModule).Assembly.GetType("Orbit.Modules.Payments.Infrastructure.Persistence.PaymentsDbContext", true)!,
            typeof(OrderingModule).Assembly.GetType("Orbit.Modules.Ordering.Infrastructure.Persistence.OrderingDbContext", true)!,
            typeof(FulfillmentModule).Assembly.GetType("Orbit.Modules.Fulfillment.Infrastructure.Persistence.FulfillmentDbContext", true)!,
        ];
        await using AsyncServiceScope scope = sp.CreateAsyncScope();
        foreach (Type t in dbContextTypes)
        {
            await ((DbContext)scope.ServiceProvider.GetRequiredService(t)).Database.MigrateAsync(ct).ConfigureAwait(false);
        }
    }

    private static Task InitializeRabbitTopologyAsync(IServiceProvider sp, CancellationToken ct)
    {
        RabbitMqTopologyInitializer init = sp.GetRequiredService<RabbitMqTopologyInitializer>();
        IEnumerable<ConsumerQueueTopology> queues = sp.GetServices<ConsumerQueueRegistration>()
            .Where(q => q.PublisherModule is not null)
            .Select(q => new ConsumerQueueTopology(q.PublisherModule!, q.QueueName, q.RoutingKeys));
        return init.InitializeAsync(["catalog", .. OutboxModules], queues, ct);
    }

    private static void RegisterConsumedEvents(IntegrationEventTypeRegistry registry) => registry
        .Register<ProductPublishedIntegrationEvent>(CatalogEventTypes.ProductPublished, 1)
        .Register<PaymentAuthorizedIntegrationEvent>(PaymentsEventTypes.PaymentAuthorized, 1)
        .Register<PaymentFailedIntegrationEvent>(PaymentsEventTypes.PaymentFailed, 1)
        .Register<ReservationExpiredIntegrationEvent>(InventoryEventTypes.ReservationExpired, 1)
        .Register<OrderGroupPlacedIntegrationEvent>(OrderingEventTypes.OrderGroupPlaced, 1)
        .Register<OrderGroupRejectedIntegrationEvent>(OrderingEventTypes.OrderGroupRejected, 1)
        .Register<OrderConfirmedIntegrationEvent>(OrderingEventTypes.OrderConfirmed, 1)
        .Register<OrderCancelledIntegrationEvent>(OrderingEventTypes.OrderCancelled, 1)
        .Register<LineCancelledIntegrationEvent>(OrderingEventTypes.LineCancelled, 1)
        .Register<ReturnApprovedIntegrationEvent>(OrderingEventTypes.ReturnApproved, 1)
        .Register<ReturnCompletedIntegrationEvent>(OrderingEventTypes.ReturnCompleted, 1)
        .Register<ReturnWindowClosedIntegrationEvent>(OrderingEventTypes.ReturnWindowClosed, 1)
        .Register<ShipmentCreatedIntegrationEvent>(FulfillmentEventTypes.ShipmentCreated, 1)
        .Register<ShipmentDeliveredIntegrationEvent>(FulfillmentEventTypes.ShipmentDelivered, 1)
        .Register<ReturnReceivedIntegrationEvent>(FulfillmentEventTypes.ReturnReceived, 1);

    private sealed class FakeIdentityApi(TimeProvider clock) : IIdentityApi
    {
        public Task<UserProfileDto?> GetUserProfileAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult<UserProfileDto?>(new UserProfileDto(userId, userId.ToString("D"), $"user-{userId:N}@orbit.test", "+201001234567", "Orbit User", true, "Active", clock.GetUtcNow()));

        public Task<bool> IsEmailVerifiedAsync(Guid userId, CancellationToken ct) => Task.FromResult(true);

        public Task<bool> IsUserSuspendedAsync(Guid userId, CancellationToken ct) => Task.FromResult(false);

        public Task<IReadOnlyList<string>> GetUserRolesAsync(Guid userId, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-UserId", out var uid) || string.IsNullOrWhiteSpace(uid))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new("sub", uid.ToString()), new("email_verified", "true")];
            if (Request.Headers.TryGetValue("X-Test-Role", out var role) && !string.IsNullOrWhiteSpace(role))
            {
                claims.Add(new(ClaimTypes.Role, role.ToString()));
            }

            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
        }
    }
}
