using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Infrastructure;
using Orbit.Modules.Pricing.Infrastructure.Messaging;
using Orbit.Worker.Outbox;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;

using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace Orbit.Modules.Pricing.IntegrationTests.Fixtures;

[CollectionDefinition(Name)]
public sealed class PricingIntegrationSuite : ICollectionFixture<PricingIntegrationFixture>
{
    public const string Name = "Pricing PostgreSQL RabbitMQ Concurrency";
}

public sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private long _utcTicks = initialUtcNow.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void SetUtcNow(DateTimeOffset utcNow) => Interlocked.Exchange(ref _utcTicks, utcNow.UtcTicks);

    public void Advance(TimeSpan delta) => Interlocked.Add(ref _utcTicks, delta.Ticks);
}

public sealed record ObservedPricingEvent(
    string RoutingKey,
    string EventType,
    Guid EventId,
    string AggregateId,
    string PayloadJson);

public sealed class PricingIntegrationFixture : IAsyncLifetime
{
    private const string ObserverQueueName = "pricing-integration-tests.observer";

    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    public static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("orbit_pricing_test")
        .WithUsername("orbit_admin")
        .WithPassword("orbit_admin_pass")
        .WithCommand("-c", "max_connections=250")
        .Build();

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4.0-alpine")
        .WithUsername("orbit")
        .WithPassword("orbit_test_pass")
        .Build();

    private readonly ConcurrentQueue<ObservedPricingEvent> _observedEvents = new();

    private IHost? _host;
    private NpgsqlDataSource? _dataSource;
    private RabbitMqConnectionProvider? _rabbitConnectionProvider;
    private RabbitMqEventPublisher? _rabbitEventPublisher;
    private OutboxBatchProcessor? _outboxBatchProcessor;
    private IChannel? _observerChannel;

    public MutableTimeProvider Clock { get; } = new(BaseUtcNow);

    public IServiceScopeFactory ScopeFactory => _host!.Services.GetRequiredService<IServiceScopeFactory>();

    public IReadOnlyCollection<ObservedPricingEvent> ObservedEvents => [.. _observedEvents];

    public async ValueTask InitializeAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await Task.WhenAll(_postgres.StartAsync(ct), _rabbitMq.StartAsync(ct)).ConfigureAwait(false);

        string cs = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            MaxPoolSize = 150,
            Timeout = 120,
            CommandTimeout = 60,
        }.ConnectionString;

        _dataSource = NpgsqlDataSource.Create(cs);

        RabbitMqOptions rabbitOptions = new()
        {
            ConnectionString = _rabbitMq.GetConnectionString(),
            Mandatory = true,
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
            publisherModules: [PricingModule.ModuleName, "ordering", "catalog", "payments"],
            consumerQueues:
            [
                new ConsumerQueueTopology("catalog", PricingConsumers.CatalogQueueName, ["catalog.product-published"]),
                new ConsumerQueueTopology(
                    "ordering",
                    PricingConsumers.OrderingQueueName,
                    [OrderingEventTypes.OrderGroupPlaced, OrderingEventTypes.OrderCancelled, OrderingEventTypes.OrderGroupRejected]),
                new ConsumerQueueTopology("payments", PricingConsumers.PaymentsQueueName, ["payments.payment-failed"]),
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
            new OutboxPublisherOptions { BatchSize = 200 },
            Clock,
            NullLogger<OutboxBatchProcessor>.Instance);

        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();
        builder.Logging.SetMinimumLevel(LogLevel.Error);
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddOrbitPersistence();
        builder.Services.AddPricingModule(cs, builder.Configuration);
        builder.Services.AddOrbitRabbitMqPublisher(rabbitOptions);
        builder.Services.AddOrbitRabbitMqConsumer(
            new RabbitMqConsumerOptions(),
            registry => registry.RegisterPricingIntegrationEvents());

        _host = builder.Build();

        Type dbContextType = typeof(PricingModule).Assembly.GetType(
            "Orbit.Modules.Pricing.Infrastructure.Persistence.PricingDbContext",
            throwOnError: true)!;
        await using (AsyncServiceScope scope = _host.Services.CreateAsyncScope())
        {
            await ((DbContext)scope.ServiceProvider.GetRequiredService(dbContextType))
                .Database.MigrateAsync(ct)
                .ConfigureAwait(false);
        }

        await _host.StartAsync(ct).ConfigureAwait(false);

        RabbitMqConsumerHost consumerHost = _host.Services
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

        if (_host is not null)
        {
            await _host.StopAsync().ConfigureAwait(false);
            _host.Dispose();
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

    public AsyncServiceScope CreateScope() => _host!.Services.CreateAsyncScope();

    public async Task ResetDatabaseAsync(CancellationToken ct)
    {
        Clock.SetUtcNow(BaseUtcNow);
        while (_observedEvents.TryDequeue(out _))
        {
        }

        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            """
            TRUNCATE TABLE
                pricing.promotion_budget_usages,
                pricing.promotions,
                pricing.platform_campaigns,
                pricing.coupon_redemptions,
                pricing.coupon_user_usages,
                pricing.coupons,
                pricing.price_entries,
                pricing.price_lists,
                pricing.outbox_messages,
                pricing.inbox_messages;
            """,
            cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<Guid> SeedCouponAsync(
        Guid storeId,
        string code,
        int? globalCap,
        int perUserLimit,
        CancellationToken ct,
        DateTimeOffset? startsAt = null,
        DateTimeOffset? endsAt = null)
    {
        DateTimeOffset now = Clock.GetUtcNow();
        Guid couponId = Guid.CreateVersion7(now);
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO pricing.coupons (
                id, store_id, code, discount_kind, percentage,
                global_cap, per_user_limit, starts_at, ends_at,
                used_count, is_active, is_stackable, allow_flash_sale_items,
                created_at, updated_at)
            VALUES (
                @Id, @StoreId, @Code, 'Percentage', 20.00,
                @GlobalCap, @PerUserLimit, @StartsAt, @EndsAt,
                0, TRUE, TRUE, FALSE,
                @Now, @Now);
            """,
            new
            {
                Id = couponId,
                StoreId = storeId,
                Code = code,
                GlobalCap = globalCap,
                PerUserLimit = perUserLimit,
                StartsAt = (startsAt ?? now.AddHours(-1)).ToUniversalTime(),
                EndsAt = (endsAt ?? now.AddHours(24)).ToUniversalTime(),
                Now = now.ToUniversalTime(),
            },
            cancellationToken: ct)).ConfigureAwait(false);

        return couponId;
    }

    public async Task<Guid> SeedPromotionAsync(
        Guid storeId,
        string name,
        long? totalBudgetMinorUnits,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        CancellationToken ct,
        IReadOnlyList<Guid>? targetSkuIds = null)
    {
        DateTimeOffset now = Clock.GetUtcNow();
        Guid promotionId = Guid.CreateVersion7(now);
        string targetSkuJson = JsonSerializer.Serialize(targetSkuIds ?? []);

        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO pricing.promotions (
                id, store_id, name, stage, stacking_group, priority,
                starts_at, ends_at, total_budget_minor_units, spent_budget_minor_units,
                budget_currency, allows_coupon_stacking, is_active,
                rule_discount_kind, rule_percentage, rule_currency, rule_funding, rule_target_sku_ids,
                created_at, updated_at)
            VALUES (
                @Id, @StoreId, @Name, 'Item', 'Exclusive', 10,
                @StartsAt, @EndsAt, @TotalBudget, 0,
                'EGP', TRUE, TRUE,
                'Percentage', 15.00, 'EGP', 'Vendor', CAST(@TargetSkuIds AS jsonb),
                @Now, @Now);
            """,
            new
            {
                Id = promotionId,
                StoreId = storeId,
                Name = name,
                StartsAt = startsAt.ToUniversalTime(),
                EndsAt = endsAt.ToUniversalTime(),
                TotalBudget = totalBudgetMinorUnits,
                TargetSkuIds = targetSkuJson,
                Now = now.ToUniversalTime(),
            },
            cancellationToken: ct)).ConfigureAwait(false);

        return promotionId;
    }

    public async Task<int> FlushPricingOutboxAsync(CancellationToken ct)
    {
        IDbConnectionFactory connectionFactory = _host!.Services.GetRequiredService<IDbConnectionFactory>();
        OutboxSchemaRegistration registration = new(PricingModule.ModuleName, PricingModule.SchemaName, connectionFactory);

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

    public async Task PublishOrderCancelledAsync(OrderCancelledIntegrationEvent evt, CancellationToken ct)
    {
        string payload = JsonSerializer.Serialize(evt, WebJsonOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            eventId: evt.EventId,
            type: OrderingEventTypes.OrderCancelled,
            version: 1,
            occurredAt: evt.OccurredAt,
            correlationId: evt.OrderGroupId.ToString("D"),
            causationId: null,
            traceParent: null,
            aggregateId: evt.SubOrderId.ToString("D"),
            aggregateVersion: 1,
            payload: payload);

        ReadOnlyMemory<byte> body = new SystemTextJsonEnvelopeSerializer().SerializeEnvelope(envelope);
        await using IChannel channel = await _rabbitConnectionProvider!.CreatePublishChannelAsync(ct).ConfigureAwait(false);
        await channel.BasicPublishAsync(
            exchange: "orbit.ordering",
            routingKey: OrderingEventTypes.OrderCancelled,
            mandatory: true,
            basicProperties: new BasicProperties
            {
                DeliveryMode = DeliveryModes.Persistent,
                MessageId = evt.EventId.ToString("D"),
            },
            body: body,
            cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task WaitForPricingInboxProcessedAsync(Guid eventId, TimeSpan timeout, CancellationToken ct)
    {
        bool processed = await PollUntilAsync(
            async () => await QuerySingleAsync<bool>(
                "SELECT EXISTS (SELECT 1 FROM pricing.inbox_messages WHERE event_id = @EventId AND processed_at IS NOT NULL);",
                new { EventId = eventId },
                ct).ConfigureAwait(false),
            timeout,
            TimeSpan.FromMilliseconds(50),
            ct).ConfigureAwait(false);

        Assert.True(processed, $"Timed out waiting for pricing inbox message '{eventId:D}' to commit.");
    }

    public async Task WaitForObservedEventsAsync(
        Func<IReadOnlyCollection<ObservedPricingEvent>, bool> predicate,
        TimeSpan timeout,
        CancellationToken ct)
    {
        bool satisfied = await PollUntilAsync(
            () => Task.FromResult(predicate(ObservedEvents)),
            timeout,
            TimeSpan.FromMilliseconds(50),
            ct).ConfigureAwait(false);

        Assert.True(satisfied, $"Timed out waiting for expected Pricing RabbitMQ events. Observed: {_observedEvents.Count}");
    }

    public async Task<T> QuerySingleAsync<T>(string sql, object? param, CancellationToken ct)
    {
        await using NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await conn.QuerySingleAsync<T>(new CommandDefinition(sql, param, cancellationToken: ct)).ConfigureAwait(false);
    }

    public static Task<T[]> RunConcurrentAsync<T>(int count, Func<int, Task<T>> action, CancellationToken ct)
    {
        TaskCompletionSource startGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<T>[] tasks =
        [
            .. Enumerable.Range(0, count).Select(async i =>
            {
                await startGate.Task.ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                return await action(i).ConfigureAwait(false);
            }),
        ];

        startGate.SetResult();
        return Task.WhenAll(tasks);
    }

    private async Task InitializeObserverAsync(DefaultRoutingKeyResolver routingKeyResolver, CancellationToken ct)
    {
        IConnection connection = await _rabbitConnectionProvider!.GetConnectionAsync(ct).ConfigureAwait(false);
        _observerChannel = await connection.CreateChannelAsync(cancellationToken: ct).ConfigureAwait(false);

        string pricingExchange = routingKeyResolver.ResolveExchange(PricingModule.ModuleName);
        await _observerChannel.QueueDeclareAsync(ObserverQueueName, durable: false, exclusive: false, autoDelete: false, cancellationToken: ct).ConfigureAwait(false);
        await _observerChannel.QueueBindAsync(ObserverQueueName, pricingExchange, "#", cancellationToken: ct).ConfigureAwait(false);

        AsyncEventingBasicConsumer consumer = new(_observerChannel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            string rawJson = Encoding.UTF8.GetString(ea.Body.Span);
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            JsonElement root = doc.RootElement;
            _observedEvents.Enqueue(new ObservedPricingEvent(
                ea.RoutingKey,
                root.GetProperty("type").GetString()!,
                root.GetProperty("eventId").GetGuid(),
                root.GetProperty("aggregateId").GetString()!,
                root.GetProperty("payload").GetString()!));

            await _observerChannel.BasicAckAsync(ea.DeliveryTag, multiple: false).ConfigureAwait(false);
        };

        await _observerChannel.BasicConsumeAsync(ObserverQueueName, autoAck: false, consumer: consumer, cancellationToken: ct).ConfigureAwait(false);
    }

    private static async Task<bool> PollUntilAsync(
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
}
