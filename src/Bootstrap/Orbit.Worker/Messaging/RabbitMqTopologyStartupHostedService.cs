using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.Worker.Outbox;

namespace Orbit.Worker.Messaging;

internal sealed partial class RabbitMqTopologyStartupHostedService(
    RabbitMqTopologyInitializer topologyInitializer,
    IEnumerable<OutboxSchemaRegistration> outboxSchemas,
    IEnumerable<ConsumerQueueRegistration> consumerQueues,
    ILogger<RabbitMqTopologyStartupHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        string[] publisherModules = [.. outboxSchemas.Select(static s => s.Module)];
        ConsumerQueueTopology[] topologies =
        [
            .. consumerQueues.Select(static q => new ConsumerQueueTopology(
                q.PublisherModule ?? q.ConsumerModule,
                q.QueueName,
                q.RoutingKeys)),
        ];

        await topologyInitializer
            .InitializeAsync(publisherModules, topologies, cancellationToken)
            .ConfigureAwait(false);

        LogTopologyInitialized(logger, publisherModules.Length, topologies.Length);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(
        EventId = 9201,
        Level = LogLevel.Information,
        Message = "Initialized RabbitMQ topology for {PublisherModuleCount} publisher module(s) and {ConsumerQueueCount} consumer queue(s).")]
    private static partial void LogTopologyInitialized(
        ILogger logger,
        int publisherModuleCount,
        int consumerQueueCount);
}
