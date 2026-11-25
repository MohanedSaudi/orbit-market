namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

/// <summary>Configuration for the in-house RabbitMQ publisher and topology provisioner.</summary>
public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    /// <summary>AMQP connection URI (e.g. amqp://user:pass@host:5672/). Never logged.</summary>
    public string ConnectionString { get; init; } = string.Empty;

    /// <summary>
    /// When <c>true</c> (recommended production default), unroutable messages trigger a publish failure
    /// and outbox rows remain unprocessed.
    /// When <c>false</c>, broker confirmation can occur even when no consumer queue receives the message.
    /// </summary>
    public bool Mandatory { get; init; } = true;

    public TimeSpan PublishConfirmTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public TimeSpan ConnectionTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public int MaxChannelPoolSize { get; init; } = 16;

    public string DeadLetterExchangeName { get; init; } = "orbit.dlx";

    public string ClientProvidedName { get; init; } = "orbit-publisher";

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString) || !Uri.TryCreate(ConnectionString, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme is not "amqp" and not "amqps"))
        {
            throw new ArgumentException("RabbitMQ ConnectionString must be a valid amqp:// or amqps:// URI.", nameof(ConnectionString));
        }

        if (PublishConfirmTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(PublishConfirmTimeout), "PublishConfirmTimeout must be greater than zero.");
        }

        if (ConnectionTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ConnectionTimeout), "ConnectionTimeout must be greater than zero.");
        }

        if (MaxChannelPoolSize is < 1 or > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxChannelPoolSize), "MaxChannelPoolSize must be between 1 and 256.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(DeadLetterExchangeName);
    }
}
