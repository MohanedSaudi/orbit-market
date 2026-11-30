using System.Text.Json;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

using RabbitMQ.Client;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Consumer;

public sealed record TestOrderGroupPlacedEvent(Guid OrderGroupId, decimal TotalAmount);

public sealed record TestOrderGroupPlacedEventV2(Guid OrderGroupId, decimal TotalAmount, string Currency);

public sealed record TestCascadingDomainEvent(Guid EventId, DateTimeOffset OccurredAt, int Version, Guid OrderGroupId)
    : IDomainEvent;

public sealed record TestCascadingIntegrationEvent(Guid OrderGroupId);

public sealed class ConsumedOrderAggregate : AggregateRoot<Guid>
{
    private ConsumedOrderAggregate()
        : base()
    {
        Notes = string.Empty;
    }

    private ConsumedOrderAggregate(Guid id, Guid orderGroupId, decimal totalAmount, string notes)
        : base(id)
    {
        OrderGroupId = orderGroupId;
        TotalAmount = totalAmount;
        Notes = notes;
    }

    public Guid OrderGroupId { get; private set; }

    public decimal TotalAmount { get; private set; }

    public string Notes { get; private set; }

    public static ConsumedOrderAggregate Create(
        Guid orderGroupId,
        decimal totalAmount,
        string notes,
        bool raiseCascadingEvent,
        TimeProvider timeProvider)
    {
        var aggregate = new ConsumedOrderAggregate(Guid.CreateVersion7(), orderGroupId, totalAmount, notes);
        if (raiseCascadingEvent)
        {
            aggregate.RaiseDomainEvent(new TestCascadingDomainEvent(
                Guid.CreateVersion7(),
                timeProvider.GetUtcNow(),
                Version: 1,
                OrderGroupId: orderGroupId));
        }

        return aggregate;
    }
}

public sealed class ConsumerTestSchemaProvider(string schema)
{
    public string Schema { get; } = schema;
}

public sealed class ConsumerTestDbContext(
    DbContextOptions<ConsumerTestDbContext> options,
    ConsumerTestSchemaProvider schemaProvider,
    TimeProvider timeProvider,
    IOutboxContext? outboxContext = null,
    IOutboxEventMapper? outboxEventMapper = null)
    : ModuleDbContextBase(options, timeProvider, outboxContext, outboxEventMapper: outboxEventMapper ?? DefaultOutboxMapper)
{
    public const string CascadingEventType = "consumer-test.order-cascaded";

    private static readonly IOutboxEventMapper DefaultOutboxMapper = new OutboxEventMapper()
        .Map<TestCascadingDomainEvent>(
            CascadingEventType,
            e => new TestCascadingIntegrationEvent(e.OrderGroupId));

    public override string Schema => schemaProvider.Schema;

    public DbSet<ConsumedOrderAggregate> ConsumedOrders => Set<ConsumedOrderAggregate>();

    protected override void ConfigureModuleModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ConsumedOrderAggregate>(builder =>
        {
            builder.ToTable("consumed_orders");
            builder.HasKey(x => x.Id);
            builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            builder.Property(x => x.OrderGroupId).HasColumnName("order_group_id").IsRequired();
            builder.Property(x => x.TotalAmount).HasColumnName("total_amount").HasColumnType("numeric(18,2)").IsRequired();
            builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(256).IsRequired();
        });
    }
}

public sealed class DynamicSchemaModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) =>
        context is ConsumerTestDbContext testDb
            ? (context.GetType(), testDb.Schema, designTime)
            : (context.GetType(), designTime);
}

public static class ConsumerTestHelper
{
    public const string OrderPlacedEventType = "ordering.order-group-placed";

    public static JsonSerializerOptions WebJsonOptions { get; } = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<RetryQueueStage> FastRetryStages { get; } =
    [
        new(".retry.1s", TimeSpan.FromMilliseconds(50)),
        new(".retry.5s", TimeSpan.FromMilliseconds(60)),
        new(".retry.30s", TimeSpan.FromMilliseconds(70)),
        new(".retry.2m", TimeSpan.FromMilliseconds(80)),
        new(".retry.10m", TimeSpan.FromMilliseconds(90))
    ];

    public static async Task CreateConsumerSchemaAsync(string connectionString, string schema, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);

        string sql = $"""
            CREATE SCHEMA IF NOT EXISTS "{schema}";

            CREATE TABLE IF NOT EXISTS "{schema}".inbox_messages (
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
                error text NULL
            );

            CREATE TABLE IF NOT EXISTS "{schema}".outbox_messages (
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
                error text NULL,
                attempt_count integer NOT NULL DEFAULT 0,
                next_attempt_at timestamptz NULL,
                quarantined_at timestamptz NULL
            );

            CREATE TABLE IF NOT EXISTS "{schema}".consumed_orders (
                id uuid PRIMARY KEY,
                order_group_id uuid NOT NULL,
                total_amount numeric(18,2) NOT NULL,
                notes varchar(256) NOT NULL
            );

            CREATE TABLE IF NOT EXISTS "{schema}".dapper_audit_entries (
                id uuid PRIMARY KEY,
                event_id uuid NOT NULL,
                note text NOT NULL
            );
            """;

        await conn.ExecuteAsync(new CommandDefinition(sql, cancellationToken: ct));
    }

    public static async Task DeclareFastTopologyAsync(
        IRabbitMqConnectionProvider connectionProvider,
        string publisherModule,
        string queueName,
        IReadOnlyList<string> routingKeys,
        IReadOnlyList<RetryQueueStage>? retryStages,
        CancellationToken ct,
        string dlxName = "orbit.dlx",
        bool declareRetryQueues = true,
        bool declareDlq = true,
        int? deliveryLimit = null)
    {
        string moduleExchange = $"orbit.{publisherModule}";
        string dlqName = $"{queueName}.dlq";

        await using IChannel channel = await connectionProvider.CreateChannelAsync(ct);

        await channel.ExchangeDeclareAsync(dlxName, ExchangeType.Direct, durable: true, autoDelete: false, arguments: null, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(moduleExchange, ExchangeType.Topic, durable: true, autoDelete: false, arguments: null, cancellationToken: ct);

        if (declareDlq)
        {
            await channel.QueueDeclareAsync(
                dlqName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" },
                cancellationToken: ct);

            await channel.QueueBindAsync(dlqName, dlxName, queueName, arguments: null, cancellationToken: ct);
        }

        var mainArgs = new Dictionary<string, object?>
        {
            ["x-queue-type"] = "quorum",
            ["x-dead-letter-exchange"] = dlxName,
            ["x-dead-letter-routing-key"] = queueName,
            ["x-dead-letter-strategy"] = "at-least-once",
            ["x-overflow"] = "reject-publish"
        };

        if (deliveryLimit.HasValue)
        {
            mainArgs["x-delivery-limit"] = deliveryLimit.Value;
        }

        await channel.QueueDeclareAsync(
            queueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: mainArgs,
            cancellationToken: ct);

        foreach (string key in routingKeys)
        {
            await channel.QueueBindAsync(queueName, moduleExchange, key, arguments: null, cancellationToken: ct);
        }

        if (declareRetryQueues)
        {
            IReadOnlyList<RetryQueueStage> stages = retryStages ?? FastRetryStages;
            foreach (RetryQueueStage stage in stages)
            {
                string retryQueueName = $"{queueName}{stage.Suffix}";
                int ttlMs = checked((int)stage.Delay.TotalMilliseconds);

                await channel.QueueDeclareAsync(
                    retryQueueName,
                    durable: true,
                    exclusive: false,
                    autoDelete: false,
                    arguments: new Dictionary<string, object?>
                    {
                        ["x-queue-type"] = "quorum",
                        ["x-message-ttl"] = ttlMs,
                        ["x-dead-letter-exchange"] = string.Empty,
                        ["x-dead-letter-routing-key"] = queueName,
                        ["x-dead-letter-strategy"] = "at-least-once",
                        ["x-overflow"] = "reject-publish"
                    },
                    cancellationToken: ct);
            }
        }
    }

    public static async Task<int> CountRowsAsync(string connectionString, string schema, string table, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        return await conn.ExecuteScalarAsync<int>(
            new CommandDefinition($"""SELECT COUNT(*) FROM "{schema}".{table};""", cancellationToken: ct));
    }

    public static async Task<bool> WaitUntilAsync(Func<Task<bool>> predicate, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        while (!cts.IsCancellationRequested)
        {
            if (await predicate())
            {
                return true;
            }

            try
            {
                await Task.Delay(25, cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        return await predicate();
    }

    public static async Task<BasicGetResult?> WaitForQueueMessageAsync(
        IRabbitMqConnectionProvider connectionProvider,
        string queueName,
        TimeSpan timeout,
        CancellationToken ct)
    {
        await using IChannel channel = await connectionProvider.CreateChannelAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        while (!cts.IsCancellationRequested)
        {
            BasicGetResult? result = await channel.BasicGetAsync(queueName, autoAck: true, cancellationToken: ct);
            if (result is not null)
            {
                return result;
            }

            try
            {
                await Task.Delay(30, cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        return await channel.BasicGetAsync(queueName, autoAck: true, cancellationToken: ct);
    }

    public static IntegrationEventEnvelope CreateOrderPlacedEnvelope(
        Guid? eventId = null,
        Guid? orderGroupId = null,
        decimal totalAmount = 250.50m,
        int version = 1,
        string? correlationId = "corr-1",
        string? causationId = "cause-1",
        string? traceParent = null,
        long aggregateVersion = 3)
    {
        Guid ogId = orderGroupId ?? Guid.CreateVersion7();
        string payload = JsonSerializer.Serialize(
            new TestOrderGroupPlacedEvent(ogId, totalAmount),
            WebJsonOptions);

        return IntegrationEventEnvelope.Create(
            eventId: eventId ?? Guid.CreateVersion7(),
            type: OrderPlacedEventType,
            version: version,
            occurredAt: TimeProvider.System.GetUtcNow(),
            correlationId: correlationId,
            causationId: causationId,
            traceParent: traceParent,
            aggregateId: ogId.ToString("D"),
            aggregateVersion: aggregateVersion,
            payload: payload);
    }

    public static RabbitMqEventPublisher CreatePublisher(IRabbitMqConnectionProvider connectionProvider, RabbitMqOptions options) =>
        new(
            connectionProvider,
            options,
            new DefaultRoutingKeyResolver(),
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqEventPublisher>.Instance);

    public static ServiceProvider BuildEfConsumerServices(
        string pgConnectionString,
        string schema,
        Action<IServiceCollection> configureHandlers,
        bool enableRetryOnFailure = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(new ConsumerTestSchemaProvider(schema));
        services.AddOrbitConsumerScopedServices();
        services.AddDbContext<ConsumerTestDbContext>(opt =>
        {
            opt.UseNpgsql(pgConnectionString, npgsql =>
            {
                if (enableRetryOnFailure)
                {
                    npgsql.EnableRetryOnFailure(2);
                }
            });
            opt.ReplaceService<IModelCacheKeyFactory, DynamicSchemaModelCacheKeyFactory>();
        });
        configureHandlers(services);
        return services.BuildServiceProvider();
    }

    public static ServiceProvider BuildDapperConsumerServices(
        string pgConnectionString,
        Action<IServiceCollection> configureHandlers)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        NpgsqlDataSource dataSource = NpgsqlDataSource.Create(pgConnectionString);
        services.AddSingleton(dataSource);
        services.AddSingleton<IDbConnectionFactory>(_ => new NpgsqlConnectionFactory(dataSource, ownsDataSources: true));
        services.AddOrbitConsumerScopedServices();
        configureHandlers(services);
        return services.BuildServiceProvider();
    }
}
