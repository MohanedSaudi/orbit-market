namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

/// <summary>Base exception for messaging publish failures, distinguishing broker-wide from message-specific errors.</summary>
public abstract class MessagePublishException : Exception
{
    protected MessagePublishException(string message, bool isBrokerWideFailure, Exception? innerException = null)
        : base(message, innerException)
    {
        IsBrokerWideFailure = isBrokerWideFailure;
    }

    public bool IsBrokerWideFailure { get; }
}

/// <summary>Raised when <see cref="RabbitMqOptions.Mandatory"/> is true and RabbitMQ returns an unroutable message.</summary>
public sealed class UnroutableMessageException : MessagePublishException
{
    public UnroutableMessageException(string exchange, string routingKey, string replyText)
        : base($"Message published to exchange '{exchange}' with routing key '{routingKey}' was unroutable ({replyText}).", isBrokerWideFailure: false)
    {
        Exchange = exchange;
        RoutingKey = routingKey;
        ReplyText = replyText;
    }

    public string Exchange { get; }

    public string RoutingKey { get; }

    public string ReplyText { get; }
}

/// <summary>Raised when an integration event envelope or payload cannot be serialized or deserialized.</summary>
public sealed class MessageSerializationException : MessagePublishException
{
    public MessageSerializationException(string message, Exception? innerException = null)
        : base(message, isBrokerWideFailure: false, innerException)
    {
    }
}

/// <summary>Raised when RabbitMQ negatively acknowledges (NACKs) a published message.</summary>
public sealed class BrokerNackException : MessagePublishException
{
    public BrokerNackException(string message, Exception? innerException = null)
        : base(message, isBrokerWideFailure: true, innerException)
    {
    }
}

/// <summary>Raised when waiting for a RabbitMQ publisher confirmation exceeds the configured timeout.</summary>
public sealed class PublishConfirmTimeoutException : MessagePublishException
{
    public PublishConfirmTimeoutException(TimeSpan timeout, Exception? innerException = null)
        : base($"RabbitMQ publisher confirmation timed out after {timeout.TotalMilliseconds:F0} ms.", isBrokerWideFailure: true, innerException)
    {
        Timeout = timeout;
    }

    public TimeSpan Timeout { get; }
}

/// <summary>Raised when the RabbitMQ broker connection or channel is unavailable or closed unexpectedly.</summary>
public sealed class BrokerUnavailableException : MessagePublishException
{
    public BrokerUnavailableException(string message, Exception? innerException = null)
        : base(message, isBrokerWideFailure: true, innerException)
    {
    }
}
