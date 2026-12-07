using System.Globalization;

using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace Orbit.Api.Admin;

internal sealed class RabbitMqDlqReplayService(
    TimeProvider timeProvider,
    IRabbitMqConnectionProvider? connectionProvider = null) : IDlqReplayService
{
    public const string ReplayedByHeader = "x-orbit-replayed-by";
    public const string ReplayedAtHeader = "x-orbit-replayed-at";
    public const string ReplayReasonHeader = "x-orbit-replay-reason";

    private static readonly Error BrokerUnavailableError =
        Error.Failure("Admin.DlqBrokerUnavailable", "RabbitMQ broker is unavailable for DLQ replay.");

    public async Task<Result<DlqReplayResult>> ReplayAsync(
        DlqReplayCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (connectionProvider is null)
        {
            return BrokerUnavailableError;
        }

        string trimmed = command.QueueName.Trim();
        string baseQueue = trimmed.EndsWith(".dlq", StringComparison.Ordinal)
            ? trimmed[..^4]
            : trimmed;
        string dlqQueue = $"{baseQueue}.dlq";

        try
        {
            await using IChannel consumeChannel = await connectionProvider
                .CreateChannelAsync(cancellationToken)
                .ConfigureAwait(false);
            await using IChannel publishChannel = await connectionProvider
                .CreatePublishChannelAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                await consumeChannel.QueueDeclarePassiveAsync(dlqQueue, cancellationToken).ConfigureAwait(false);
                await consumeChannel.QueueDeclarePassiveAsync(baseQueue, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode == 404)
            {
                return Error.NotFound(
                    "Admin.DlqNotFound",
                    $"Queue '{baseQueue}' or dead-letter queue '{dlqQueue}' does not exist.");
            }

            List<ReplayedDlqMessageDto> replayed = [];
            DateTimeOffset replayedAt = timeProvider.GetUtcNow();

            for (int i = 0; i < command.MaxMessages; i++)
            {
                BasicGetResult? delivery = await consumeChannel
                    .BasicGetAsync(dlqQueue, autoAck: false, cancellationToken)
                    .ConfigureAwait(false);
                if (delivery is null)
                {
                    break;
                }

                string messageId = string.IsNullOrWhiteSpace(delivery.BasicProperties.MessageId)
                    ? Guid.CreateVersion7().ToString("D")
                    : delivery.BasicProperties.MessageId;

                var headers = delivery.BasicProperties.Headers is null
                    ? new Dictionary<string, object?>(StringComparer.Ordinal)
                    : new Dictionary<string, object?>(delivery.BasicProperties.Headers, StringComparer.Ordinal);

                headers[ConsumerHeaderNames.RetryCount] = 0;
                headers[ReplayedByHeader] = command.ActorId;
                headers[ReplayedAtHeader] = replayedAt.ToString("O", CultureInfo.InvariantCulture);
                if (!string.IsNullOrWhiteSpace(command.Reason))
                {
                    headers[ReplayReasonHeader] = command.Reason.Trim();
                }

                var props = new BasicProperties
                {
                    DeliveryMode = DeliveryModes.Persistent,
                    MessageId = messageId,
                    Type = delivery.BasicProperties.Type,
                    CorrelationId = delivery.BasicProperties.CorrelationId,
                    ContentType = string.IsNullOrWhiteSpace(delivery.BasicProperties.ContentType)
                        ? "application/json"
                        : delivery.BasicProperties.ContentType,
                    ContentEncoding = string.IsNullOrWhiteSpace(delivery.BasicProperties.ContentEncoding)
                        ? "utf-8"
                        : delivery.BasicProperties.ContentEncoding,
                    Timestamp = delivery.BasicProperties.Timestamp.UnixTime != 0
                        ? delivery.BasicProperties.Timestamp
                        : new AmqpTimestamp(replayedAt.ToUnixTimeSeconds()),
                    Headers = headers,
                };

                BasicReturnEventArgs? returned = null;
                AsyncEventHandler<BasicReturnEventArgs> onReturn = (_, args) =>
                {
                    returned = args;
                    return Task.CompletedTask;
                };

                publishChannel.BasicReturnAsync += onReturn;
                try
                {
                    await publishChannel.BasicPublishAsync(
                        exchange: string.Empty,
                        routingKey: baseQueue,
                        mandatory: true,
                        basicProperties: props,
                        body: delivery.Body,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    publishChannel.BasicReturnAsync -= onReturn;
                }

                if (returned is not null)
                {
                    await consumeChannel
                        .BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, cancellationToken)
                        .ConfigureAwait(false);
                    return Error.Failure(
                        "Admin.DlqReplayUnroutable",
                        $"Replayed message '{messageId}' could not be routed to '{baseQueue}': {returned.ReplyText}");
                }

                await consumeChannel
                    .BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken)
                    .ConfigureAwait(false);

                replayed.Add(new ReplayedDlqMessageDto(
                    messageId,
                    delivery.BasicProperties.Type,
                    delivery.BasicProperties.CorrelationId));
            }

            return Result.Success(new DlqReplayResult(baseQueue, dlqQueue, replayed));
        }
        catch (Exception ex) when (ex is BrokerUnavailableException
            or BrokerNackException
            or BrokerUnreachableException
            or AlreadyClosedException
            or PublishException
            or OperationInterruptedException
            or IOException
            or TimeoutException)
        {
            return BrokerUnavailableError;
        }
    }
}
