using System.Text.RegularExpressions;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

/// <summary>Database transaction ownership mode for a consumer module schema.</summary>
public enum ConsumerTransactionMode
{
    EfCore = 0,
    Dapper = 1
}

/// <summary>Global configuration for <see cref="RabbitMqConsumerHost"/>.</summary>
public sealed partial class RabbitMqConsumerOptions
{
    public const string SectionName = "RabbitMqConsumer";

    public ushort PrefetchCount { get; init; } = 16;

    public int MaxConcurrency { get; init; } = 4;

    public TimeSpan HandlerExecutionTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan DatabaseCommandTimeout { get; init; } = TimeSpan.FromSeconds(15);

    public TimeSpan PublishConfirmTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public TimeSpan GracefulDrainTimeout { get; init; } = TimeSpan.FromSeconds(15);

    public TimeSpan RecoveryInitialBackoff { get; init; } = TimeSpan.FromMilliseconds(200);

    public TimeSpan RecoveryMaxBackoff { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// When <c>true</c> (production default), <see cref="RabbitMqConsumerHost.StartAsync"/> verifies that every
    /// registered integration event type matching a queue's routing keys has at least one DI handler registered
    /// before subscribing to RabbitMQ.
    /// </summary>
    public bool ValidateHandlersOnStartup { get; init; } = true;

    /// <summary>
    /// When <c>true</c> (production default), <see cref="RabbitMqConsumerHost.StartAsync"/> passively verifies
    /// (<c>QueueDeclarePassiveAsync</c>) that each main queue, all five retry stage queues, and <c>&lt;queue&gt;.dlq</c>
    /// exist on the broker without redeclaring production queues.
    /// </summary>
    public bool ValidateTopologyOnStartup { get; init; } = true;

    /// <summary>
    /// Ordered 5-stage retry schedule. Defaults to <see cref="RabbitMqRetrySchedule.Stages"/> (1s, 5s, 30s, 2m, 10m).
    /// Override with short TTL stages in integration tests (matching the declared test retry queue TTLs).
    /// </summary>
    public IReadOnlyList<RetryQueueStage> RetryStages { get; init; } = RabbitMqRetrySchedule.Stages;

    public void Validate()
    {
        if (PrefetchCount is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(PrefetchCount), "PrefetchCount must be between 1 and 1000.");
        }

        if (MaxConcurrency is < 1 or > 128)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxConcurrency), "MaxConcurrency must be between 1 and 128.");
        }

        ValidatePositiveTimeout(HandlerExecutionTimeout, nameof(HandlerExecutionTimeout));
        ValidatePositiveTimeout(DatabaseCommandTimeout, nameof(DatabaseCommandTimeout));
        ValidatePositiveTimeout(PublishConfirmTimeout, nameof(PublishConfirmTimeout));
        ValidatePositiveTimeout(GracefulDrainTimeout, nameof(GracefulDrainTimeout));
        ValidatePositiveTimeout(RecoveryInitialBackoff, nameof(RecoveryInitialBackoff));
        ValidatePositiveTimeout(RecoveryMaxBackoff, nameof(RecoveryMaxBackoff));

        if (RecoveryMaxBackoff < RecoveryInitialBackoff)
        {
            throw new ArgumentOutOfRangeException(nameof(RecoveryMaxBackoff), "RecoveryMaxBackoff must be >= RecoveryInitialBackoff.");
        }

        ValidateRetryStages(RetryStages, nameof(RetryStages));
    }

    internal static void ValidateRetryStages(IReadOnlyList<RetryQueueStage> stages, string paramName)
    {
        int expectedCount = RabbitMqRetrySchedule.Stages.Count;
        if (stages is null || stages.Count != expectedCount)
        {
            throw new ArgumentException(
                $"Exactly {expectedCount} ordered retry stages must be configured to match RabbitMqRetrySchedule.Stages.",
                paramName);
        }

        HashSet<string> suffixes = new(StringComparer.Ordinal);
        foreach (RetryQueueStage stage in stages)
        {
            if (stage is null || string.IsNullOrWhiteSpace(stage.Suffix))
            {
                throw new ArgumentException("Retry stage suffix cannot be null or whitespace.", paramName);
            }

            string normalizedSuffix = stage.Suffix.Trim();
            if (!RetrySuffixRegex().IsMatch(normalizedSuffix))
            {
                throw new ArgumentException(
                    $"Retry stage suffix '{stage.Suffix}' must match ^\\.[a-z0-9._-]{{1,63}}$.",
                    paramName);
            }

            if (stage.Delay <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(paramName, $"Retry stage '{stage.Suffix}' delay must be greater than zero.");
            }

            if (!suffixes.Add(normalizedSuffix))
            {
                throw new ArgumentException($"Duplicate retry stage suffix '{stage.Suffix}'.", paramName);
            }
        }
    }

    private static void ValidatePositiveTimeout(TimeSpan timeout, string paramName)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(paramName, $"{paramName} must be greater than zero.");
        }
    }

    [GeneratedRegex(@"^\.[a-z0-9._-]{1,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex RetrySuffixRegex();
}

/// <summary>
/// Declarative registration binding one durable quorum consumer queue to a consumer module's PostgreSQL schema
/// under Model A (module-level transactional inbox deduplication).
/// </summary>
public sealed class ConsumerQueueRegistration
{
    private ConsumerQueueRegistration(
        string queueName,
        string consumerModule,
        string schema,
        string? publisherModule,
        IReadOnlyList<string> routingKeys,
        ConsumerTransactionMode transactionMode,
        Type? dbContextType,
        IDbConnectionFactory? connectionFactory,
        ushort? prefetchCountOverride,
        int? maxConcurrencyOverride,
        IReadOnlyList<RetryQueueStage>? retryStagesOverride)
    {
        QueueName = MessagingIdentifiers.ValidateQueueName(queueName);
        ConsumerModule = MessagingIdentifiers.ValidateModuleName(consumerModule);
        Schema = MessagingIdentifiers.ValidateSchemaName(schema);
        PublisherModule = string.IsNullOrWhiteSpace(publisherModule)
            ? null
            : MessagingIdentifiers.ValidateModuleName(publisherModule);

        if (routingKeys is null || routingKeys.Count == 0)
        {
            throw new ArgumentException(
                $"Consumer queue '{QueueName}' must declare at least one routing key for startup inbox-boundary validation.",
                nameof(routingKeys));
        }

        List<string> normalizedKeys = new(routingKeys.Count);
        foreach (string key in routingKeys)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            normalizedKeys.Add(key.Trim());
        }

        RoutingKeys = normalizedKeys;
        TransactionMode = transactionMode;
        DbContextType = dbContextType;
        ConnectionFactory = connectionFactory;
        PrefetchCountOverride = prefetchCountOverride;
        MaxConcurrencyOverride = maxConcurrencyOverride;
        RetryStagesOverride = retryStagesOverride;
    }

    public string QueueName { get; }

    public string ConsumerModule { get; }

    public string Schema { get; }

    public string? PublisherModule { get; }

    public IReadOnlyList<string> RoutingKeys { get; }

    public ConsumerTransactionMode TransactionMode { get; }

    public Type? DbContextType { get; }

    public IDbConnectionFactory? ConnectionFactory { get; }

    public ushort? PrefetchCountOverride { get; }

    public int? MaxConcurrencyOverride { get; }

    public IReadOnlyList<RetryQueueStage>? RetryStagesOverride { get; }

    public static ConsumerQueueRegistration ForEfCore<TDbContext>(
        string queueName,
        string consumerModule,
        string schema,
        string? publisherModule,
        IReadOnlyList<string> routingKeys,
        ushort? prefetchCountOverride = null,
        int? maxConcurrencyOverride = null,
        IReadOnlyList<RetryQueueStage>? retryStagesOverride = null)
        where TDbContext : ModuleDbContextBase
        => new(
            queueName,
            consumerModule,
            schema,
            publisherModule,
            routingKeys,
            ConsumerTransactionMode.EfCore,
            typeof(TDbContext),
            connectionFactory: null,
            prefetchCountOverride,
            maxConcurrencyOverride,
            retryStagesOverride);

    public static ConsumerQueueRegistration ForDapper(
        string queueName,
        string consumerModule,
        string schema,
        string? publisherModule,
        IReadOnlyList<string> routingKeys,
        IDbConnectionFactory? connectionFactory = null,
        ushort? prefetchCountOverride = null,
        int? maxConcurrencyOverride = null,
        IReadOnlyList<RetryQueueStage>? retryStagesOverride = null)
        => new(
            queueName,
            consumerModule,
            schema,
            publisherModule,
            routingKeys,
            ConsumerTransactionMode.Dapper,
            dbContextType: null,
            connectionFactory,
            prefetchCountOverride,
            maxConcurrencyOverride,
            retryStagesOverride);
}
