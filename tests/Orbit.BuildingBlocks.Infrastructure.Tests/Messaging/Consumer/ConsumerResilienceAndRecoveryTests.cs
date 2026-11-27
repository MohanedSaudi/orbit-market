using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Publisher;

using RabbitMQ.Client;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Consumer;

[Collection(MessagingPublisherTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class ConsumerResilienceAndRecoveryTests(PostgresFixture postgres, RabbitMqFixture rabbitMq)
{
    [Fact]
    public async Task AmbiguousCommitOutcome_AfterWalCommit_VerifiesFreshConnectionAndAcksWithoutBurningRetryBudget()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"amb_commit_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        long commitUnknownCount = 0;
        long commitVerifiedCount = 0;
        long retryCount = 0;
        long dlqCount = 0;
        using var meter = CreateResilienceMeterListener(
            queueName,
            onCommitUnknown: () => Interlocked.Increment(ref commitUnknownCount),
            onCommitVerified: () => Interlocked.Increment(ref commitVerifiedCount),
            onRetry: () => Interlocked.Increment(ref retryCount),
            onDlq: () => Interlocked.Increment(ref dlqCount));

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        int handlerCalls = 0;
        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new CascadingEfHandler(sp.GetRequiredService<ConsumerTestDbContext>(), TimeProvider.System, () => Interlocked.Increment(ref handlerCalls))));

        var reg = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider,
            rabbitOptions,
            new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [reg],
            registry,
            services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System,
            NullLogger<RabbitMqConsumerHost>.Instance,
            afterCommitBeforeReturnHookAsync: (_, _) => throw new IOException("Simulated TCP reset after PostgreSQL WAL commit."));

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), "corr-amb", null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":215.00}""");
        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        bool verifiedAndAcked = await ConsumerTestHelper.WaitUntilAsync(async () =>
        {
            await using IChannel ch = await provider.CreateChannelAsync(ct);
            QueueDeclareOk ok = await ch.QueueDeclarePassiveAsync(queueName, ct);
            return Volatile.Read(ref commitVerifiedCount) == 1 && ok.MessageCount == 0;
        }, TimeSpan.FromSeconds(10), ct);

        Assert.True(verifiedAndAcked);
        await host.StopAsync(ct);

        // Persisted inbox, business, and cascading outbox state are all committed atomically; ZERO retries or DLQ!
        Assert.Equal(1, Volatile.Read(ref handlerCalls));
        Assert.Equal(1, Volatile.Read(ref commitUnknownCount));
        Assert.Equal(1, Volatile.Read(ref commitVerifiedCount));
        Assert.Equal(0, Volatile.Read(ref retryCount));
        Assert.Equal(0, Volatile.Read(ref dlqCount));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "outbox_messages", ct));
    }

    [Fact]
    public async Task IndirectEfUnitOfWorkCallInsideHandler_RejectedFailClosed_RollsBackAllChangesAndSuspendsQueue()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"uow_conflict_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        long txViolationCount = 0;
        long infraFailureCount = 0;
        long dlqCount = 0;
        using var meter = CreateResilienceMeterListener(
            queueName,
            onTxViolation: () => Interlocked.Increment(ref txViolationCount),
            onInfraFailure: () => Interlocked.Increment(ref infraFailureCount),
            onDlq: () => Interlocked.Increment(ref dlqCount));

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc =>
            {
                sc.AddModuleUnitOfWork<ConsumerTestDbContext>();
                sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                    new IndirectEfUnitOfWorkHandler(
                        sp.GetRequiredService<ConsumerTestDbContext>(),
                        sp.GetRequiredService<IUnitOfWork>(),
                        TimeProvider.System));
            });

        var reg = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [reg], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        Guid eventId = Guid.CreateVersion7();
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            eventId, eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":90.00}""");
        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        bool suspended = await ConsumerTestHelper.WaitUntilAsync(
            () => Task.FromResult(host.FaultedQueues.ContainsKey(queueName)),
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(suspended);
        Assert.Equal(ConsumerFailureReasons.HandlerTransactionViolation, host.FaultedQueues[queueName]);

        await host.StopAsync(ct);

        // Inbox, business, and outbox rows ALL rolled back; message preserved in main queue (NOT drained to DLQ)!
        Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
        Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "consumed_orders", ct));
        Assert.Equal(0, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "outbox_messages", ct));
        Assert.Equal(1, Volatile.Read(ref txViolationCount));
        Assert.Equal(1, Volatile.Read(ref infraFailureCount));
        Assert.Equal(0, Volatile.Read(ref dlqCount));

        await using IChannel inspect = await provider.CreateChannelAsync(ct);
        Assert.Null(await inspect.BasicGetAsync($"{queueName}.dlq", autoAck: true, cancellationToken: ct));
        BasicGetResult? preserved = await inspect.BasicGetAsync(queueName, autoAck: true, cancellationToken: ct);
        Assert.NotNull(preserved);
        Assert.Equal(eventId, new SystemTextJsonEnvelopeSerializer().DeserializeEnvelope(preserved.Body).EventId);
    }

    [Fact]
    public async Task UnauthorizedEfCoreCommitInsideHandler_DetectedFailClosed_SuspendsQueueAndPreservesMessage()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"unauth_tx_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildEfConsumerServices(
            postgres.AdminConnectionString,
            schema,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new RogueCommitEfHandler(sp.GetRequiredService<ConsumerTestDbContext>())));

        var reg = ConsumerQueueRegistration.ForEfCore<ConsumerTestDbContext>(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [reg], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":33.00}""");
        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        bool suspended = await ConsumerTestHelper.WaitUntilAsync(
            () => Task.FromResult(host.FaultedQueues.TryGetValue(queueName, out string? r) && r == ConsumerFailureReasons.HandlerTransactionViolation),
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(suspended);
        await host.StopAsync(ct);

        // Queue suspended immediately without draining to DLQ.
        await using IChannel inspect = await provider.CreateChannelAsync(ct);
        Assert.Null(await inspect.BasicGetAsync($"{queueName}.dlq", autoAck: true, cancellationToken: ct));
    }

    [Fact]
    public async Task MissingHandlerRegistration_RejectedFailFastOnStartupBeforeSubscribing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"miss_start_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        // Intentionally register NO IIntegrationEventHandler<TestOrderGroupPlacedEvent>!
        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(postgres.AdminConnectionString, _ => { });

        var reg = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages, ValidateHandlersOnStartup = true },
            [reg], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(ct));
        Assert.Contains("IIntegrationEventHandler", ex.Message, StringComparison.Ordinal);

        // Verify host never subscribed to the queue!
        await using IChannel inspect = await provider.CreateChannelAsync(ct);
        QueueDeclareOk ok = await inspect.QueueDeclarePassiveAsync(queueName, ct);
        Assert.Equal(0u, ok.ConsumerCount);
    }

    [Fact]
    public async Task RuntimeMissingHandler_SuspendsQueueAndPreservesValidMessageInsteadOfDrainingToDlq()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"miss_run_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(postgres.AdminConnectionString, _ => { });

        var reg = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions,
            new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages, ValidateHandlersOnStartup = false },
            [reg], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        Guid eventId = Guid.CreateVersion7();
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            eventId, eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":44.00}""");
        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        bool suspended = await ConsumerTestHelper.WaitUntilAsync(
            () => Task.FromResult(host.FaultedQueues.TryGetValue(queueName, out string? r) && r == ConsumerFailureReasons.MissingHandler),
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(suspended);
        await host.StopAsync(ct);

        // Valid business message preserved in main queue — NOT drained into DLQ!
        await using IChannel inspect = await provider.CreateChannelAsync(ct);
        Assert.Null(await inspect.BasicGetAsync($"{queueName}.dlq", autoAck: true, cancellationToken: ct));
        BasicGetResult? preserved = await inspect.BasicGetAsync(queueName, autoAck: true, cancellationToken: ct);
        Assert.NotNull(preserved);
        Assert.Equal(eventId, new SystemTextJsonEnvelopeSerializer().DeserializeEnvelope(preserved.Body).EventId);
    }

    [Fact]
    public async Task IncompatibleEventIdCollision_SuspendsQueueAndNeverSilentlyAcknowledges()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"collide_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventTypeA = $"ordering.order-placed-{suffix}";
        string eventTypeB = $"ordering.order-updated-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventTypeA, eventTypeB], ConsumerTestHelper.FastRetryStages, ct);

        long collisionMetric = 0;
        long duplicateMetric = 0;
        using var meter = CreateResilienceMeterListener(
            queueName,
            onIdentityCollision: () => Interlocked.Increment(ref collisionMetric),
            onDuplicate: () => Interlocked.Increment(ref duplicateMetric));

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventTypeA, version: 1);
        registry.Register<TestOrderGroupPlacedEventV2>(eventTypeB, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(
            postgres.AdminConnectionString,
            sc =>
            {
                sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>, DapperSimpleHandler>();
                sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEventV2>, DapperSimpleV2Handler>();
            });

        var reg = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, [eventTypeA, eventTypeB]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, new RabbitMqConsumerOptions { RetryStages = ConsumerTestHelper.FastRetryStages },
            [reg], registry, services.GetRequiredService<IServiceScopeFactory>(),
            new SystemTextJsonEnvelopeSerializer(), TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        Guid sharedEventId = Guid.CreateVersion7();
        Guid ogId = Guid.CreateVersion7();

        // 1. Publish legitimate event A with sharedEventId and wait until committed.
        IntegrationEventEnvelope envA = IntegrationEventEnvelope.Create(
            sharedEventId, eventTypeA, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            ogId.ToString("D"), 1, $$"""{"orderGroupId":"{{ogId}}","totalAmount":100.00}""");
        await publisher.PublishEnvelopeAsync(envA, producerModule, eventTypeA, ct);

        bool committedA = await ConsumerTestHelper.WaitUntilAsync(
            async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct) == 1,
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(committedA);

        // 2. Publish DIFFERENT event B with the EXACT SAME EventId -> incompatible collision!
        IntegrationEventEnvelope envB = IntegrationEventEnvelope.Create(
            sharedEventId, eventTypeB, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            ogId.ToString("D"), 1, $$"""{"orderGroupId":"{{ogId}}","totalAmount":999.00,"currency":"EGP"}""");
        await publisher.PublishEnvelopeAsync(envB, producerModule, eventTypeB, ct);

        bool suspended = await ConsumerTestHelper.WaitUntilAsync(
            () => Task.FromResult(host.FaultedQueues.TryGetValue(queueName, out string? r) && r == ConsumerFailureReasons.EventIdentityCollision),
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(suspended);
        await host.StopAsync(ct);

        Assert.Equal(1, Volatile.Read(ref collisionMetric));
        Assert.Equal(0, Volatile.Read(ref duplicateMetric));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct));

        // Colliding message was NOT silently ACKed — still preserved on queue for operator inspection!
        await using IChannel inspect = await provider.CreateChannelAsync(ct);
        BasicGetResult? preserved = await inspect.BasicGetAsync(queueName, autoAck: true, cancellationToken: ct);
        Assert.NotNull(preserved);
        Assert.Equal(eventTypeB, new SystemTextJsonEnvelopeSerializer().DeserializeEnvelope(preserved.Body).Type);
    }

    [Fact]
    public async Task QuorumDeliveryLimitExhaustion_PreservesMessageIntoDlqViaAtLeastOnceDeadLettering()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"quorum_dl_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);

        // Real RabbitMQ 4.0 quorum queue with x-delivery-limit=2, orbit.dlx + at-least-once + reject-publish,
        // and intentionally missing retry queues so consumer repeatedly requeues until broker delivery-limit dead-letters it!
        await ConsumerTestHelper.DeclareFastTopologyAsync(
            provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct,
            declareRetryQueues: false, declareDlq: true, deliveryLimit: 2);

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(
            postgres.AdminConnectionString,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>, AlwaysThrowHandler>());

        var consumerOptions = new RabbitMqConsumerOptions
        {
            RetryStages = ConsumerTestHelper.FastRetryStages,
            ValidateTopologyOnStartup = false,
            RecoveryInitialBackoff = TimeSpan.FromMilliseconds(40),
            RecoveryMaxBackoff = TimeSpan.FromMilliseconds(80)
        };

        var reg = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, consumerOptions, [reg], registry,
            services.GetRequiredService<IServiceScopeFactory>(), new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        Guid eventId = Guid.CreateVersion7();
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            eventId, eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":15.00}""");
        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        // Broker must safely preserve the message in <queue>.dlq once x-delivery-limit=2 is exhausted!
        BasicGetResult? dlqMsg = await ConsumerTestHelper.WaitForQueueMessageAsync(provider, $"{queueName}.dlq", TimeSpan.FromSeconds(15), ct);
        await host.StopAsync(ct);

        Assert.NotNull(dlqMsg);
        Assert.Equal(eventId, new SystemTextJsonEnvelopeSerializer().DeserializeEnvelope(dlqMsg.Body).EventId);
    }

    [Fact]
    public async Task BrokerConnectionAbortDuringActiveProcessing_RecoversWithSingleSubscriptionAndDeduplicates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"recov_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var consumerProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await using var controlProvider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(controlProvider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(
            postgres.AdminConnectionString,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>, DapperSimpleHandler>());

        var consumerOptions = new RabbitMqConsumerOptions
        {
            RetryStages = ConsumerTestHelper.FastRetryStages,
            RecoveryInitialBackoff = TimeSpan.FromMilliseconds(60),
            RecoveryMaxBackoff = TimeSpan.FromMilliseconds(200)
        };

        var reg = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            consumerProvider, rabbitOptions, consumerOptions, [reg], registry,
            services.GetRequiredService<IServiceScopeFactory>(), new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        // Forcefully abort the consumer's underlying RabbitMQ connection to trigger recovery!
        IConnection activeConn = await consumerProvider.GetConnectionAsync(ct);
        await activeConn.AbortAsync(ct);

        // Wait until host recovers and re-subscribes with strictly ONE consumer (no duplicate subscriptions!).
        bool recovered = await ConsumerTestHelper.WaitUntilAsync(async () =>
        {
            await using IChannel ch = await controlProvider.CreateChannelAsync(ct);
            QueueDeclareOk ok = await ch.QueueDeclarePassiveAsync(queueName, ct);
            return ok.ConsumerCount == 1;
        }, TimeSpan.FromSeconds(15), ct);
        Assert.True(recovered);

        // Give any racing automatic topology recovery a moment, then assert strictly 1 consumer remains!
        await Task.Delay(300, ct);
        await using (IChannel verifyCh = await controlProvider.CreateChannelAsync(ct))
        {
            QueueDeclareOk ok = await verifyCh.QueueDeclarePassiveAsync(queueName, ct);
            Assert.Equal(1u, ok.ConsumerCount);
        }

        // Publish an event after recovery and verify clean processing!
        await using var publisher = ConsumerTestHelper.CreatePublisher(controlProvider, rabbitOptions);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":77.00}""");
        await publisher.PublishEnvelopeAsync(envelope, producerModule, eventType, ct);

        bool processed = await ConsumerTestHelper.WaitUntilAsync(
            async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct) == 1,
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(processed);

        await host.StopAsync(ct);
    }

    [Fact]
    public async Task ConcurrentRetryPublications_UnderParallelHandlerFailures_AllConfirmedWithoutChannelCorruption()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"conc_retry_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        var attemptsByEvent = new ConcurrentDictionary<Guid, int>();
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(
            postgres.AdminConnectionString,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new FailFirstAttemptDapperHandler(sp.GetRequiredService<IConsumerTransactionAccessor>(), attemptsByEvent)));

        var consumerOptions = new RabbitMqConsumerOptions
        {
            PrefetchCount = 12,
            MaxConcurrency = 6,
            RetryStages = ConsumerTestHelper.FastRetryStages
        };

        var reg = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, consumerOptions, [reg], registry,
            services.GetRequiredService<IServiceScopeFactory>(), new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        const int messageCount = 10;
        for (int i = 0; i < messageCount; i++)
        {
            IntegrationEventEnvelope env = IntegrationEventEnvelope.Create(
                Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
                Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":{{i + 10}}}""");
            await publisher.PublishEnvelopeAsync(env, producerModule, eventType, ct);
        }

        bool allRecovered = await ConsumerTestHelper.WaitUntilAsync(
            async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct) == messageCount,
            TimeSpan.FromSeconds(15),
            ct);
        Assert.True(allRecovered);

        await host.StopAsync(ct);

        Assert.Equal(messageCount, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
        Assert.All(attemptsByEvent.Values, count => Assert.Equal(2, count));
    }

    [Fact]
    public async Task GracefulShutdown_AllowsInFlightTransactionsToCommitAndAckWithinDrainTimeout()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"drain_ok_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        var startedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(
            postgres.AdminConnectionString,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new TimedDapperHandler(sp.GetRequiredService<IConsumerTransactionAccessor>(), TimeSpan.FromMilliseconds(250), () => startedTcs.TrySetResult())));

        var consumerOptions = new RabbitMqConsumerOptions
        {
            GracefulDrainTimeout = TimeSpan.FromSeconds(5),
            RetryStages = ConsumerTestHelper.FastRetryStages
        };

        var reg = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, consumerOptions, [reg], registry,
            services.GetRequiredService<IServiceScopeFactory>(), new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        IntegrationEventEnvelope env = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":50.00}""");
        await publisher.PublishEnvelopeAsync(env, producerModule, eventType, ct);

        await startedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

        // Initiate graceful shutdown while handler is actively running -> must commit AND ack cleanly!
        await host.StopAsync(ct);

        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct));

        await using IChannel inspect = await provider.CreateChannelAsync(ct);
        Assert.Null(await inspect.BasicGetAsync(queueName, autoAck: false, cancellationToken: ct));
    }

    [Fact]
    public async Task ConfirmedRetryTransferFollowedByAckFailure_RecordsAckFailureMetricAndDeduplicatesRedelivery()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"xfer_ackfail_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        long ackFailures = 0;
        long retries = 0;
        using var meter = CreateResilienceMeterListener(
            queueName,
            onAckFailure: () => Interlocked.Increment(ref ackFailures),
            onRetry: () => Interlocked.Increment(ref retries));

        int calls = 0;
        int ackFaultInjected = 0;
        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(
            postgres.AdminConnectionString,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new FailFirstAttemptSingleHandler(sp.GetRequiredService<IConsumerTransactionAccessor>(), () => Interlocked.Increment(ref calls))));

        var consumerOptions = new RabbitMqConsumerOptions
        {
            RetryStages = ConsumerTestHelper.FastRetryStages,
            RecoveryInitialBackoff = TimeSpan.FromMilliseconds(50),
            RecoveryMaxBackoff = TimeSpan.FromMilliseconds(150)
        };

        var reg = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, consumerOptions, [reg], registry,
            services.GetRequiredService<IServiceScopeFactory>(), new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance,
            beforeAckHookAsync: async (ch, token) =>
            {
                // Fail ACK right after the confirmed retry publish on attempt 1!
                if (Interlocked.Exchange(ref ackFaultInjected, 1) == 0)
                {
                    await ch.CloseAsync(cancellationToken: token);
                }
            });

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        IntegrationEventEnvelope env = IntegrationEventEnvelope.Create(
            Guid.CreateVersion7(), eventType, 1, TimeProvider.System.GetUtcNow(), null, null, null,
            Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":61.00}""");
        await publisher.PublishEnvelopeAsync(env, producerModule, eventType, ct);

        // Both the requeued original and the retry-queue copy arrive; inbox deduplication commits strictly ONE business row!
        bool settled = await ConsumerTestHelper.WaitUntilAsync(async () =>
        {
            await using IChannel ch = await provider.CreateChannelAsync(ct);
            QueueDeclareOk ok = await ch.QueueDeclarePassiveAsync(queueName, ct);
            int rows = await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct);
            return rows == 1 && ok.MessageCount == 0 && Volatile.Read(ref ackFailures) >= 1;
        }, TimeSpan.FromSeconds(15), ct);

        Assert.True(settled);
        await host.StopAsync(ct);

        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "inbox_messages", ct));
        Assert.Equal(1, await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct));
        Assert.True(Volatile.Read(ref retries) >= 1);
        Assert.True(Volatile.Read(ref ackFailures) >= 1);
    }

    [Fact]
    public async Task ConcurrentDeliveries_KeepW3cTraceIdsAndTransactionScopesStrictlyIsolated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string schema = $"iso_{suffix}";
        string producerModule = $"ord_{suffix}";
        string consumerModule = $"inv_{suffix}";
        string queueName = $"{consumerModule}.on-{producerModule}";
        string eventType = $"ordering.order-placed-{suffix}";

        await ConsumerTestHelper.CreateConsumerSchemaAsync(postgres.AdminConnectionString, schema, ct);
        var rabbitOptions = new RabbitMqOptions { ConnectionString = rabbitMq.ConnectionString, Mandatory = true };
        await using var provider = new RabbitMqConnectionProvider(rabbitOptions, NullLogger<RabbitMqConnectionProvider>.Instance);
        await ConsumerTestHelper.DeclareFastTopologyAsync(provider, producerModule, queueName, [eventType], ConsumerTestHelper.FastRetryStages, ct);

        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MessagingTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(activityListener);

        var observed = new ConcurrentDictionary<Guid, (string? AmbientTraceId, int AccessorHash)>();
        var barrier = new CountdownEvent(3);

        var registry = new IntegrationEventTypeRegistry();
        registry.Register<TestOrderGroupPlacedEvent>(eventType, version: 1);

        await using ServiceProvider services = ConsumerTestHelper.BuildDapperConsumerServices(
            postgres.AdminConnectionString,
            sc => sc.AddScoped<IIntegrationEventHandler<TestOrderGroupPlacedEvent>>(sp =>
                new IsolationBarrierHandler(sp.GetRequiredService<IConsumerTransactionAccessor>(), barrier, observed)));

        var consumerOptions = new RabbitMqConsumerOptions
        {
            PrefetchCount = 6,
            MaxConcurrency = 3,
            RetryStages = ConsumerTestHelper.FastRetryStages
        };

        var reg = ConsumerQueueRegistration.ForDapper(queueName, consumerModule, schema, producerModule, [eventType]);
        await using var host = new RabbitMqConsumerHost(
            provider, rabbitOptions, consumerOptions, [reg], registry,
            services.GetRequiredService<IServiceScopeFactory>(), new SystemTextJsonEnvelopeSerializer(),
            TimeProvider.System, NullLogger<RabbitMqConsumerHost>.Instance);

        await host.StartAsync(ct);
        await host.WaitUntilReadyAsync(ct);

        await using var publisher = ConsumerTestHelper.CreatePublisher(provider, rabbitOptions);
        Dictionary<Guid, string> expectedTraces = [];
        for (int i = 0; i < 3; i++)
        {
            Guid eventId = Guid.CreateVersion7();
            ActivityTraceId traceId = ActivityTraceId.CreateRandom();
            string traceParent = $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01";
            expectedTraces[eventId] = traceId.ToString();

            IntegrationEventEnvelope env = IntegrationEventEnvelope.Create(
                eventId, eventType, 1, TimeProvider.System.GetUtcNow(), null, null, traceParent,
                Guid.CreateVersion7().ToString("D"), 1, $$"""{"orderGroupId":"{{Guid.CreateVersion7()}}","totalAmount":{{i + 1}}}""");
            await publisher.PublishEnvelopeAsync(env, producerModule, eventType, ct);
        }

        // All 3 MUST run simultaneously (barrier reaches 0) and commit with strictly distinct trace IDs & DI scopes!
        bool done = await ConsumerTestHelper.WaitUntilAsync(
            async () => await ConsumerTestHelper.CountRowsAsync(postgres.AdminConnectionString, schema, "dapper_audit_entries", ct) == 3,
            TimeSpan.FromSeconds(10),
            ct);
        Assert.True(done);
        await host.StopAsync(ct);

        Assert.Equal(3, observed.Count);
        Assert.Equal(3, observed.Values.Select(v => v.AccessorHash).Distinct().Count());
        foreach ((Guid eventId, string expectedTraceId) in expectedTraces)
        {
            Assert.Equal(expectedTraceId, observed[eventId].AmbientTraceId);
        }
    }

    private static MeterListener CreateResilienceMeterListener(
        string queueName,
        Action? onCommitUnknown = null,
        Action? onCommitVerified = null,
        Action? onRetry = null,
        Action? onDlq = null,
        Action? onTxViolation = null,
        Action? onInfraFailure = null,
        Action? onIdentityCollision = null,
        Action? onDuplicate = null,
        Action? onAckFailure = null)
    {
        var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == MessagingTelemetry.MeterName)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            bool matchingQueue = false;
            string? outcome = null;
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "orbit.messaging.queue" && string.Equals(tag.Value?.ToString(), queueName, StringComparison.Ordinal))
                {
                    matchingQueue = true;
                }
                else if (tag.Key == "orbit.messaging.outcome")
                {
                    outcome = tag.Value?.ToString();
                }
            }

            if (!matchingQueue)
            {
                return;
            }

            for (long i = 0; i < measurement; i++)
            {
                switch (instrument.Name)
                {
                    case MessagingConsumerTelemetry.CommitUnknownCounterName:
                        onCommitUnknown?.Invoke();
                        break;
                    case MessagingConsumerTelemetry.MessagesConsumedCounterName when outcome == "commit_verified":
                        onCommitVerified?.Invoke();
                        break;
                    case MessagingConsumerTelemetry.MessagesRetriesCounterName:
                        onRetry?.Invoke();
                        break;
                    case MessagingConsumerTelemetry.MessagesDlqCounterName:
                        onDlq?.Invoke();
                        break;
                    case MessagingConsumerTelemetry.TransactionViolationsCounterName:
                        onTxViolation?.Invoke();
                        break;
                    case MessagingConsumerTelemetry.InfrastructureFailuresCounterName:
                        onInfraFailure?.Invoke();
                        break;
                    case MessagingConsumerTelemetry.IdentityCollisionsCounterName:
                        onIdentityCollision?.Invoke();
                        break;
                    case MessagingConsumerTelemetry.MessagesDuplicatesCounterName:
                        onDuplicate?.Invoke();
                        break;
                    case MessagingConsumerTelemetry.AckFailuresCounterName:
                        onAckFailure?.Invoke();
                        break;
                }
            }
        });
        listener.Start();
        return listener;
    }

    private sealed class CascadingEfHandler(ConsumerTestDbContext db, TimeProvider timeProvider, Action onCall)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            onCall();
            db.ConsumedOrders.Add(ConsumedOrderAggregate.Create(
                context.Message.OrderGroupId, context.Message.TotalAmount, "ambiguous-commit", raiseCascadingEvent: true, timeProvider));
            return Task.CompletedTask;
        }
    }

    private sealed class IndirectEfUnitOfWorkHandler(ConsumerTestDbContext db, IUnitOfWork unitOfWork, TimeProvider timeProvider)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public async Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            db.ConsumedOrders.Add(ConsumedOrderAggregate.Create(
                context.Message.OrderGroupId, context.Message.TotalAmount, "uow-conflict", raiseCascadingEvent: true, timeProvider));
            await using IUnitOfWorkTransaction tx = await unitOfWork.BeginTransactionAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
    }

    private sealed class RogueCommitEfHandler(ConsumerTestDbContext db)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken) =>
            db.Database.CommitTransactionAsync(cancellationToken);
    }

    private sealed class DapperSimpleHandler(IConsumerTransactionAccessor txAccessor)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken) =>
            txAccessor.ExecuteAsync(
                $"""INSERT INTO "{txAccessor.Schema}".dapper_audit_entries (id, event_id, note) VALUES (@Id, @EventId, 'simple');""",
                new { Id = Guid.CreateVersion7(), context.EventId },
                cancellationToken: cancellationToken);
    }

    private sealed class DapperSimpleV2Handler(IConsumerTransactionAccessor txAccessor)
        : IIntegrationEventHandler<TestOrderGroupPlacedEventV2>
    {
        public Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEventV2> context, CancellationToken cancellationToken) =>
            txAccessor.ExecuteAsync(
                $"""INSERT INTO "{txAccessor.Schema}".dapper_audit_entries (id, event_id, note) VALUES (@Id, @EventId, 'v2');""",
                new { Id = Guid.CreateVersion7(), context.EventId },
                cancellationToken: cancellationToken);
    }

    private sealed class AlwaysThrowHandler : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Always failing for quorum delivery-limit test.");
    }

    private sealed class FailFirstAttemptDapperHandler(
        IConsumerTransactionAccessor txAccessor,
        ConcurrentDictionary<Guid, int> attempts)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public async Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            int count = attempts.AddOrUpdate(context.EventId, 1, (_, existing) => existing + 1);
            await txAccessor.ExecuteAsync(
                $"""INSERT INTO "{txAccessor.Schema}".dapper_audit_entries (id, event_id, note) VALUES (@Id, @EventId, @Note);""",
                new { Id = Guid.CreateVersion7(), context.EventId, Note = $"attempt:{count}" },
                cancellationToken: cancellationToken);

            if (count == 1)
            {
                throw new InvalidOperationException("Transient attempt 1 failure.");
            }
        }
    }

    private sealed class FailFirstAttemptSingleHandler(
        IConsumerTransactionAccessor txAccessor,
        Func<int> nextAttempt)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public async Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            int attempt = nextAttempt();
            await txAccessor.ExecuteAsync(
                $"""INSERT INTO "{txAccessor.Schema}".dapper_audit_entries (id, event_id, note) VALUES (@Id, @EventId, 'ok');""",
                new { Id = Guid.CreateVersion7(), context.EventId },
                cancellationToken: cancellationToken);

            if (attempt == 1)
            {
                throw new InvalidOperationException("Fail attempt 1 to trigger retry transfer.");
            }
        }
    }

    private sealed class TimedDapperHandler(
        IConsumerTransactionAccessor txAccessor,
        TimeSpan delay,
        Action onStarted)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public async Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            onStarted();
            await txAccessor.ExecuteAsync(
                $"""INSERT INTO "{txAccessor.Schema}".dapper_audit_entries (id, event_id, note) VALUES (@Id, @EventId, 'drain');""",
                new { Id = Guid.CreateVersion7(), context.EventId },
                cancellationToken: cancellationToken);
            await Task.Delay(delay, cancellationToken);
        }
    }

    private sealed class IsolationBarrierHandler(
        IConsumerTransactionAccessor txAccessor,
        CountdownEvent barrier,
        ConcurrentDictionary<Guid, (string? AmbientTraceId, int AccessorHash)> observed)
        : IIntegrationEventHandler<TestOrderGroupPlacedEvent>
    {
        public async Task HandleAsync(ConsumeContext<TestOrderGroupPlacedEvent> context, CancellationToken cancellationToken)
        {
            await txAccessor.ExecuteAsync(
                $"""INSERT INTO "{txAccessor.Schema}".dapper_audit_entries (id, event_id, note) VALUES (@Id, @EventId, 'iso');""",
                new { Id = Guid.CreateVersion7(), context.EventId },
                cancellationToken: cancellationToken);

            barrier.Signal();
            Assert.True(barrier.Wait(TimeSpan.FromSeconds(5), cancellationToken));

            observed[context.EventId] = (Activity.Current?.TraceId.ToString(), txAccessor.GetHashCode());
        }
    }
}
