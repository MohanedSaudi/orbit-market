using Microsoft.Extensions.Logging;

using RabbitMQ.Client;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

/// <summary>One exponential retry delay stage declared for a consumer queue.</summary>
public sealed record RetryQueueStage(string Suffix, TimeSpan Delay);

/// <summary>Consumer queue binding declaration for <see cref="RabbitMqTopologyInitializer"/>.</summary>
public sealed record ConsumerQueueTopology(
    string PublisherModule,
    string QueueName,
    IReadOnlyList<string> RoutingKeys);

/// <summary>Canonical 5-stage exponential retry TTL schedule (spec 03-events.md Fig 2).</summary>
public static class RabbitMqRetrySchedule
{
    public static IReadOnlyList<RetryQueueStage> Stages { get; } =
    [
        new(".retry.1s", TimeSpan.FromSeconds(1)),
        new(".retry.5s", TimeSpan.FromSeconds(5)),
        new(".retry.30s", TimeSpan.FromSeconds(30)),
        new(".retry.2m", TimeSpan.FromMinutes(2)),
        new(".retry.10m", TimeSpan.FromMinutes(10))
    ];
}

/// <summary>
/// Idempotently declares module topic exchanges (<c>orbit.&lt;module&gt;</c>), durable quorum consumer queues,
/// 5-stage exponential TTL retry quorum queues dead-lettering back to the main queue, and dead-letter queues via <c>orbit.dlx</c>.
/// Note: topology provisioning prepares broker queues/bindings only; consumer retry progression and inbox deduplication are implemented in ORB-007.
/// </summary>
public sealed class RabbitMqTopologyInitializer
{
    private const string QueueTypeArgument = "x-queue-type";
    private const string QuorumQueueType = "quorum";
    private const string MessageTtlArgument = "x-message-ttl";
    private const string DeadLetterExchangeArgument = "x-dead-letter-exchange";
    private const string DeadLetterRoutingKeyArgument = "x-dead-letter-routing-key";
    private const string DeadLetterStrategyArgument = "x-dead-letter-strategy";
    private const string AtLeastOnceDeadLetterStrategy = "at-least-once";
    private const string OverflowArgument = "x-overflow";
    private const string RejectPublishOverflow = "reject-publish";

    private readonly IRabbitMqConnectionProvider _connectionProvider;
    private readonly RabbitMqOptions _options;
    private readonly IRoutingKeyResolver _routingKeyResolver;
    private readonly ILogger<RabbitMqTopologyInitializer> _logger;

    public RabbitMqTopologyInitializer(
        IRabbitMqConnectionProvider connectionProvider,
        RabbitMqOptions options,
        IRoutingKeyResolver routingKeyResolver,
        ILogger<RabbitMqTopologyInitializer> logger)
    {
        ArgumentNullException.ThrowIfNull(connectionProvider);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(routingKeyResolver);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _connectionProvider = connectionProvider;
        _options = options;
        _routingKeyResolver = routingKeyResolver;
        _logger = logger;
    }

    public async Task DeclareModuleExchangeAsync(string module, CancellationToken cancellationToken)
    {
        string exchange = _routingKeyResolver.ResolveExchange(module);

        await using IChannel channel = await _connectionProvider.CreateChannelAsync(cancellationToken).ConfigureAwait(false);
        await channel.ExchangeDeclareAsync(
            exchange: exchange,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task InitializeAsync(
        IEnumerable<string> publisherModules,
        IEnumerable<ConsumerQueueTopology> consumerQueues,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publisherModules);
        ArgumentNullException.ThrowIfNull(consumerQueues);

        HashSet<string> modules = new(StringComparer.Ordinal);
        foreach (string module in publisherModules)
        {
            modules.Add(MessagingIdentifiers.ValidateModuleName(module));
        }

        List<ConsumerQueueTopology> queues = [];
        foreach (ConsumerQueueTopology queue in consumerQueues)
        {
            ArgumentNullException.ThrowIfNull(queue);
            string normalizedModule = MessagingIdentifiers.ValidateModuleName(queue.PublisherModule);
            string normalizedQueue = MessagingIdentifiers.ValidateQueueName(queue.QueueName);

            if (queue.RoutingKeys is null || queue.RoutingKeys.Count == 0)
            {
                throw new ArgumentException($"Consumer queue '{normalizedQueue}' must declare at least one routing key.", nameof(consumerQueues));
            }

            List<string> normalizedKeys = new(queue.RoutingKeys.Count);
            foreach (string key in queue.RoutingKeys)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(key);
                normalizedKeys.Add(key.Trim());
            }

            modules.Add(normalizedModule);
            queues.Add(new ConsumerQueueTopology(normalizedModule, normalizedQueue, normalizedKeys));
        }

        await using IChannel channel = await _connectionProvider.CreateChannelAsync(cancellationToken).ConfigureAwait(false);

        // Shared direct dead-letter exchange routing dead letters by queue name to <queue>.dlq.
        await channel.ExchangeDeclareAsync(
            exchange: _options.DeadLetterExchangeName,
            type: ExchangeType.Direct,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        foreach (string module in modules)
        {
            string exchange = _routingKeyResolver.ResolveExchange(module);
            await channel.ExchangeDeclareAsync(
                exchange: exchange,
                type: ExchangeType.Topic,
                durable: true,
                autoDelete: false,
                arguments: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        foreach (ConsumerQueueTopology queue in queues)
        {
            await DeclareConsumerQueueTopologyAsync(channel, queue, cancellationToken).ConfigureAwait(false);
        }

        MessagingLog.TopologyInitialized(_logger, modules.Count, queues.Count);
    }

    private async Task DeclareConsumerQueueTopologyAsync(
        IChannel channel,
        ConsumerQueueTopology topology,
        CancellationToken cancellationToken)
    {
        string moduleExchange = _routingKeyResolver.ResolveExchange(topology.PublisherModule);
        string mainQueue = topology.QueueName;
        string dlqName = $"{mainQueue}.dlq";

        // 1. Durable quorum dead-letter queue bound to orbit.dlx with routing key = main queue name.
        await channel.QueueDeclareAsync(
            queue: dlqName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                [QueueTypeArgument] = QuorumQueueType
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        await channel.QueueBindAsync(
            queue: dlqName,
            exchange: _options.DeadLetterExchangeName,
            routingKey: mainQueue,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // 2. Durable quorum main consumer queue with at-least-once dead-lettering to orbit.dlx.
        await channel.QueueDeclareAsync(
            queue: mainQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                [QueueTypeArgument] = QuorumQueueType,
                [DeadLetterExchangeArgument] = _options.DeadLetterExchangeName,
                [DeadLetterRoutingKeyArgument] = mainQueue,
                [DeadLetterStrategyArgument] = AtLeastOnceDeadLetterStrategy,
                [OverflowArgument] = RejectPublishOverflow
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        foreach (string routingKey in topology.RoutingKeys)
        {
            await channel.QueueBindAsync(
                queue: mainQueue,
                exchange: moduleExchange,
                routingKey: routingKey,
                arguments: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        // 3. Five durable quorum TTL retry queues dead-lettering back to the main queue via default exchange.
        foreach (RetryQueueStage stage in RabbitMqRetrySchedule.Stages)
        {
            string retryQueueName = $"{mainQueue}{stage.Suffix}";
            int ttlMilliseconds = checked((int)stage.Delay.TotalMilliseconds);

            await channel.QueueDeclareAsync(
                queue: retryQueueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    [QueueTypeArgument] = QuorumQueueType,
                    [MessageTtlArgument] = ttlMilliseconds,
                    [DeadLetterExchangeArgument] = string.Empty,
                    [DeadLetterRoutingKeyArgument] = mainQueue,
                    [DeadLetterStrategyArgument] = AtLeastOnceDeadLetterStrategy,
                    [OverflowArgument] = RejectPublishOverflow
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }
}
