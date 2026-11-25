using System.Text.Json;

using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

/// <summary>Serializes and deserializes <see cref="IntegrationEventEnvelope"/> wire frames and typed payloads.</summary>
public interface IIntegrationEventEnvelopeSerializer
{
    ReadOnlyMemory<byte> SerializeEnvelope(IntegrationEventEnvelope envelope);

    IntegrationEventEnvelope DeserializeEnvelope(ReadOnlyMemory<byte> payload);

    string SerializePayload<TMessage>(TMessage message)
        where TMessage : class;
}

/// <summary>UTF-8 System.Text.Json serializer for integration event envelopes and payloads.</summary>
public sealed class SystemTextJsonEnvelopeSerializer : IIntegrationEventEnvelopeSerializer
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public ReadOnlyMemory<byte> SerializeEnvelope(IntegrationEventEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        try
        {
            return JsonSerializer.SerializeToUtf8Bytes(envelope, SerializerOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new MessageSerializationException($"Failed to serialize envelope '{envelope.EventId}'.", ex);
        }
    }

    public IntegrationEventEnvelope DeserializeEnvelope(ReadOnlyMemory<byte> payload)
    {
        if (payload.IsEmpty)
        {
            throw new MessageSerializationException("Envelope payload bytes cannot be empty.");
        }

        try
        {
            IntegrationEventEnvelope? envelope = JsonSerializer.Deserialize<IntegrationEventEnvelope>(payload.Span, SerializerOptions);
            return envelope ?? throw new MessageSerializationException("Deserialized integration event envelope was null.");
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            throw new MessageSerializationException("Failed to deserialize integration event envelope.", ex);
        }
    }

    public string SerializePayload<TMessage>(TMessage message)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);

        try
        {
            return JsonSerializer.Serialize(message, message.GetType(), SerializerOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new MessageSerializationException($"Failed to serialize message of type '{typeof(TMessage).Name}'.", ex);
        }
    }
}
