using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Publisher;

[Collection(MessagingPublisherTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class RabbitMqTopologyProvisioningTests(RabbitMqFixture rabbitMq)
{
    [Fact]
    public async Task InitializeAsync_DeclaresExchangeQuorumMainFiveRetryQueuesAndDlq_Idempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string module = $"ord_{suffix}";
        string mainQueue = $"pay_{suffix}.on-{module}";
        string routingKey = $"{module}.order.placed";

        var options = new RabbitMqOptions
        {
            ConnectionString = rabbitMq.ConnectionString
        };

        await using var connectionProvider = new RabbitMqConnectionProvider(options, NullLogger<RabbitMqConnectionProvider>.Instance);
        var initializer = new RabbitMqTopologyInitializer(
            connectionProvider,
            options,
            new DefaultRoutingKeyResolver(),
            NullLogger<RabbitMqTopologyInitializer>.Instance);

        var topology = new ConsumerQueueTopology(module, mainQueue, [routingKey]);

        // Must succeed twice identically (idempotent).
        await initializer.InitializeAsync([module], [topology], ct);
        await initializer.InitializeAsync([module], [topology], ct);

        await using IConnection verifyConnection = await rabbitMq.CreateConnectionAsync(ct);
        await using IChannel verifyChannel = await verifyConnection.CreateChannelAsync(cancellationToken: ct);

        // Verify topic exchange and DLX exist passively.
        await verifyChannel.ExchangeDeclarePassiveAsync($"orbit.{module}", ct);
        await verifyChannel.ExchangeDeclarePassiveAsync(options.DeadLetterExchangeName, ct);

        // Verify main queue, 5 retry queues, and DLQ exist passively.
        await verifyChannel.QueueDeclarePassiveAsync(mainQueue, ct);
        await verifyChannel.QueueDeclarePassiveAsync($"{mainQueue}.dlq", ct);

        string[] expectedRetrySuffixes = [".retry.1s", ".retry.5s", ".retry.30s", ".retry.2m", ".retry.10m"];
        foreach (string retrySuffix in expectedRetrySuffixes)
        {
            await verifyChannel.QueueDeclarePassiveAsync($"{mainQueue}{retrySuffix}", ct);
        }

        // Verify broker-enforced quorum & at-least-once DLX args by attempting a conflicting classic declaration (must fail with PRECONDITION_FAILED).
        await using IChannel conflictChannel = await verifyConnection.CreateChannelAsync(cancellationToken: ct);
        OperationInterruptedException conflict = await Assert.ThrowsAsync<OperationInterruptedException>(() =>
            conflictChannel.QueueDeclareAsync(
                queue: $"{mainQueue}.retry.1s",
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: new Dictionary<string, object?> { ["x-queue-type"] = "classic" },
                cancellationToken: ct));

        Assert.Equal((ushort)406, conflict.ShutdownReason?.ReplyCode);
    }

    [Fact]
    public async Task Retry1sQueue_ExpiresAfterTtl_AndRedeliversToMainQueue()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string module = $"ord_{suffix}";
        string mainQueue = $"inv_{suffix}.on-{module}";
        string retry1sQueue = $"{mainQueue}.retry.1s";

        var options = new RabbitMqOptions
        {
            ConnectionString = rabbitMq.ConnectionString
        };

        await using var connectionProvider = new RabbitMqConnectionProvider(options, NullLogger<RabbitMqConnectionProvider>.Instance);
        var initializer = new RabbitMqTopologyInitializer(
            connectionProvider,
            options,
            new DefaultRoutingKeyResolver(),
            NullLogger<RabbitMqTopologyInitializer>.Instance);

        await initializer.InitializeAsync([module], [new ConsumerQueueTopology(module, mainQueue, [$"{module}.stock.reserved"])], ct);

        await using IConnection connection = await rabbitMq.CreateConnectionAsync(ct);
        await using IChannel channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            ct);

        string expectedMessageId = Guid.CreateVersion7().ToString("D");
        byte[] body = Encoding.UTF8.GetBytes("""{"probe":"retry-ttl"}""");
        var props = new BasicProperties
        {
            Persistent = true,
            MessageId = expectedMessageId
        };

        // Publish directly to the 1s retry queue via default exchange.
        await channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: retry1sQueue,
            mandatory: true,
            basicProperties: props,
            body: body,
            cancellationToken: ct);

        // Immediately checking main queue should find nothing yet (1s TTL still pending).
        BasicGetResult? immediate = await channel.BasicGetAsync(mainQueue, autoAck: false, ct);
        Assert.Null(immediate);

        // Wait up to 5s for the 1s TTL to expire and dead-letter back into the main queue.
        BasicGetResult? redelivered = await PollQueueUntilMessageAsync(channel, mainQueue, TimeSpan.FromSeconds(5), ct);
        Assert.NotNull(redelivered);
        Assert.Equal(expectedMessageId, redelivered.BasicProperties.MessageId);
        await channel.BasicAckAsync(redelivered.DeliveryTag, multiple: false, ct);
    }

    [Fact]
    public async Task MainQueue_NackWithoutRequeue_RoutesMessageToDlq()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string module = $"ord_{suffix}";
        string mainQueue = $"ntf_{suffix}.on-{module}";
        string dlqQueue = $"{mainQueue}.dlq";
        string routingKey = $"{module}.order.cancelled";

        var options = new RabbitMqOptions
        {
            ConnectionString = rabbitMq.ConnectionString
        };

        await using var connectionProvider = new RabbitMqConnectionProvider(options, NullLogger<RabbitMqConnectionProvider>.Instance);
        var initializer = new RabbitMqTopologyInitializer(
            connectionProvider,
            options,
            new DefaultRoutingKeyResolver(),
            NullLogger<RabbitMqTopologyInitializer>.Instance);

        await initializer.InitializeAsync([module], [new ConsumerQueueTopology(module, mainQueue, [routingKey])], ct);

        await using IConnection connection = await rabbitMq.CreateConnectionAsync(ct);
        await using IChannel channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            ct);

        string expectedMessageId = Guid.CreateVersion7().ToString("D");
        var props = new BasicProperties { Persistent = true, MessageId = expectedMessageId };

        await channel.BasicPublishAsync(
            exchange: $"orbit.{module}",
            routingKey: routingKey,
            mandatory: true,
            basicProperties: props,
            body: Encoding.UTF8.GetBytes("""{"probe":"dlq"}"""),
            cancellationToken: ct);

        BasicGetResult? delivered = await PollQueueUntilMessageAsync(channel, mainQueue, TimeSpan.FromSeconds(5), ct);
        Assert.NotNull(delivered);

        // Reject without requeue so quorum main queue dead-letters via orbit.dlx to <queue>.dlq.
        await channel.BasicNackAsync(delivered.DeliveryTag, multiple: false, requeue: false, ct);

        BasicGetResult? deadLettered = await PollQueueUntilMessageAsync(channel, dlqQueue, TimeSpan.FromSeconds(5), ct);
        Assert.NotNull(deadLettered);
        Assert.Equal(expectedMessageId, deadLettered.BasicProperties.MessageId);
        await channel.BasicAckAsync(deadLettered.DeliveryTag, multiple: false, ct);
    }

    private static async Task<BasicGetResult?> PollQueueUntilMessageAsync(
        IChannel channel,
        string queueName,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = TimeProvider.System.GetUtcNow() + timeout;
        while (TimeProvider.System.GetUtcNow() < deadline)
        {
            BasicGetResult? result = await channel.BasicGetAsync(queueName, autoAck: false, cancellationToken);
            if (result is not null)
            {
                return result;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }

        return null;
    }
}
