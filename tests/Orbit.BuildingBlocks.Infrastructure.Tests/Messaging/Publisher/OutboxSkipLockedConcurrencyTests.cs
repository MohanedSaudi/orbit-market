using System.Collections.Concurrent;

using Dapper;

using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Worker.Outbox;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Publisher;

[Collection(MessagingPublisherTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class OutboxSkipLockedConcurrencyTests(PostgresFixture postgres, RabbitMqFixture rabbitMq)
{
    [Fact]
    public async Task TwoConcurrentWorkers_Polling20OutboxRows_Publish20ConfirmedMessagesWithoutOverlap()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"outbox_conc_{suffix}";
        string module = $"ord_{suffix}";
        string queueName = $"inv_{suffix}.on-{module}";
        string routingKey = $"{module}.order.placed";

        await CreateOutboxSchemaAsync(schema, ct);
        HashSet<Guid> insertedIds = [];
        for (int i = 0; i < 20; i++)
        {
            insertedIds.Add(await InsertOutboxRowAsync(schema, routingKey, i, ct));
        }

        var rabbitOptions = new RabbitMqOptions
        {
            ConnectionString = rabbitMq.ConnectionString,
            Mandatory = true
        };

        await using var provider1 = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await using var provider2 = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        var resolver = new DefaultRoutingKeyResolver();

        var initializer = new RabbitMqTopologyInitializer(
            provider1,
            rabbitOptions,
            resolver,
            NullLogger<RabbitMqTopologyInitializer>.Instance);
        await initializer.InitializeAsync([module], [new ConsumerQueueTopology(module, queueName, [routingKey])], ct);

        await using var publisher1 = new RabbitMqEventPublisher(
            provider1,
            rabbitOptions,
            resolver,
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqEventPublisher>.Instance);

        await using var publisher2 = new RabbitMqEventPublisher(
            provider2,
            rabbitOptions,
            resolver,
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqEventPublisher>.Instance);

        await using var dataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var connectionFactory = new NpgsqlConnectionFactory(dataSource);
        var registration = new OutboxSchemaRegistration(module, schema, connectionFactory);

        var workerOptions = new OutboxPublisherOptions
        {
            BatchSize = 4,
            PollInterval = TimeSpan.FromMilliseconds(20)
        };

        var processor1 = new OutboxBatchProcessor(publisher1, workerOptions, TimeProvider.System, NullLogger<OutboxBatchProcessor>.Instance);
        var processor2 = new OutboxBatchProcessor(publisher2, workerOptions, TimeProvider.System, NullLogger<OutboxBatchProcessor>.Instance);

        // Run both workers concurrently until all 20 rows are drained.
        Task<int> worker1Task = DrainSchemaAsync(processor1, registration, ct);
        Task<int> worker2Task = DrainSchemaAsync(processor2, registration, ct);

        int[] counts = await Task.WhenAll(worker1Task, worker2Task);
        Assert.Equal(20, counts[0] + counts[1]);

        // Verify all 20 rows are marked processed in PostgreSQL.
        await using NpgsqlConnection dbConn = await postgres.OpenAdminConnectionAsync(ct);
        int processedCount = await dbConn.ExecuteScalarAsync<int>(
            new CommandDefinition($"""SELECT COUNT(*) FROM "{schema}".outbox_messages WHERE processed_at IS NOT NULL;""", cancellationToken: ct));
        Assert.Equal(20, processedCount);

        // Verify RabbitMQ received exactly 20 published messages matching all 20 EventIds
        // using a push-based consumer (avoids 40 sequential BasicGet/Ack round-trips on quorum queues).
        await using IConnection verifyConn = await rabbitMq.CreateConnectionAsync(ct);
        await using IChannel verifyCh = await verifyConn.CreateChannelAsync(cancellationToken: ct);
        await verifyCh.BasicQosAsync(prefetchSize: 0, prefetchCount: 50, global: false, cancellationToken: ct);

        ConcurrentQueue<Guid> receivedIds = new();
        TaskCompletionSource allExpectedReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int receivedCount = 0;

        var consumer = new AsyncEventingBasicConsumer(verifyCh);
        consumer.ReceivedAsync += async (_, args) =>
        {
            receivedIds.Enqueue(Guid.Parse(args.BasicProperties.MessageId!));
            await verifyCh.BasicAckAsync(args.DeliveryTag, multiple: false, ct);
            if (Interlocked.Increment(ref receivedCount) >= 20)
            {
                allExpectedReceived.TrySetResult();
            }
        };

        string consumerTag = await verifyCh.BasicConsumeAsync(
            queue: queueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: ct);

        await allExpectedReceived.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);

        // Keep the consumer attached briefly to confirm no 21st duplicate arrives.
        await Task.Delay(TimeSpan.FromMilliseconds(200), ct);
        await verifyCh.BasicCancelAsync(consumerTag, cancellationToken: ct);

        Guid[] receivedSnapshot = [.. receivedIds];
        Assert.Equal(20, receivedSnapshot.Length);
        Assert.Equal(insertedIds, receivedSnapshot.ToHashSet());
    }

    [Fact]
    public async Task OutboxBatchProcessor_OnCancellation_PropagatesCancellation_AndReleasesRowLocksImmediately()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"outbox_cancel_{suffix}";
        string module = $"ord_{suffix}";

        await CreateOutboxSchemaAsync(schema, ct);
        Guid rowId = await InsertOutboxRowAsync(schema, $"{module}.cancelled.test", 0, ct);

        using var cancelCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var cancellingEndpoint = new CancellingPublishEndpoint(cancelCts);

        await using var dataSource = NpgsqlDataSource.Create(postgres.AdminConnectionString);
        await using var connectionFactory = new NpgsqlConnectionFactory(dataSource);
        var registration = new OutboxSchemaRegistration(module, schema, connectionFactory);

        var processor = new OutboxBatchProcessor(
            cancellingEndpoint,
            new OutboxPublisherOptions { BatchSize = 5 },
            TimeProvider.System,
            NullLogger<OutboxBatchProcessor>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            processor.ProcessBatchAsync(registration, cancelCts.Token));

        // Verify lock was released immediately by locking the same row with FOR UPDATE NOWAIT.
        await using NpgsqlConnection checkConn = await postgres.OpenAdminConnectionAsync(ct);
        await using NpgsqlTransaction checkTx = await checkConn.BeginTransactionAsync(ct);
        Guid? lockedId = await checkConn.ExecuteScalarAsync<Guid?>(
            new CommandDefinition(
                $"""SELECT event_id FROM "{schema}".outbox_messages WHERE event_id = @EventId AND processed_at IS NULL FOR UPDATE NOWAIT;""",
                new { EventId = rowId },
                transaction: checkTx,
                cancellationToken: ct));

        Assert.Equal(rowId, lockedId);
        await checkTx.RollbackAsync(ct);
    }

    private static async Task<int> DrainSchemaAsync(
        OutboxBatchProcessor processor,
        OutboxSchemaRegistration registration,
        CancellationToken cancellationToken)
    {
        int totalPublished = 0;
        int emptyPolls = 0;

        while (emptyPolls < 3)
        {
            OutboxBatchResult result = await processor.ProcessBatchAsync(registration, cancellationToken);
            totalPublished += result.PublishedCount;

            if (result.FetchedCount == 0)
            {
                emptyPolls++;
                await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken);
            }
            else
            {
                emptyPolls = 0;
            }
        }

        return totalPublished;
    }

    private async Task CreateOutboxSchemaAsync(string schema, CancellationToken cancellationToken)
    {
        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(cancellationToken);
        string sql = $"""
            CREATE SCHEMA "{schema}";
            CREATE TABLE "{schema}".outbox_messages (
                event_id uuid PRIMARY KEY,
                type varchar(256) NOT NULL,
                version integer NOT NULL,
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
            CREATE INDEX ix_outbox_messages_unprocessed
                ON "{schema}".outbox_messages (occurred_at, event_id)
                WHERE processed_at IS NULL AND quarantined_at IS NULL;
            """;

        await conn.ExecuteAsync(new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    private async Task<Guid> InsertOutboxRowAsync(
        string schema,
        string type,
        int index,
        CancellationToken cancellationToken)
    {
        Guid eventId = Guid.CreateVersion7();
        DateTimeOffset occurredAt = TimeProvider.System.GetUtcNow().AddMilliseconds(index);

        await using NpgsqlConnection conn = await postgres.OpenAdminConnectionAsync(cancellationToken);
        string sql = $"""
            INSERT INTO "{schema}".outbox_messages
                (event_id, type, version, occurred_at, correlation_id, causation_id, trace_parent, aggregate_id, aggregate_version, payload)
            VALUES
                (@EventId, @Type, 1, @OccurredAt, @CorrelationId, NULL, NULL, @AggregateId, @Version, CAST(@Payload AS jsonb));
            """;

        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                EventId = eventId,
                Type = type,
                OccurredAt = occurredAt,
                CorrelationId = $"corr-{index}",
                AggregateId = $"agg-{index}",
                Version = (long)index + 1,
                Payload = $$"""{"index":{{index}}}"""
            },
            cancellationToken: cancellationToken));

        return eventId;
    }

    private sealed class CancellingPublishEndpoint(CancellationTokenSource cts) : IPublishEndpoint
    {
        public Task PublishAsync<TMessage>(TMessage message, PublishContext context, CancellationToken cancellationToken)
            where TMessage : class =>
            Task.CompletedTask;

        public Task PublishEnvelopeAsync(
            IntegrationEventEnvelope envelope,
            string moduleName,
            string? routingKey = null,
            CancellationToken cancellationToken = default)
        {
            cts.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
    }
}
