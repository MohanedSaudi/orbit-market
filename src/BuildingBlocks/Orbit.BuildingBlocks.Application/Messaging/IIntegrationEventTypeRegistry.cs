using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Orbit.BuildingBlocks.Application.Messaging;

/// <summary>Stable (event name, schema version) key identifying an integration event contract.</summary>
public sealed record IntegrationEventTypeKey(string EventType, int Version);

/// <summary>
/// Maps stable Contracts event names and schema versions (e.g. <c>ordering.order-group-placed</c>, v1)
/// to Contracts payload CLR types. Never uses CLR full names, assembly-qualified names, or reflection activation.
/// </summary>
public interface IIntegrationEventTypeRegistry
{
    IReadOnlyDictionary<IntegrationEventTypeKey, Type> Registrations { get; }

    bool IsKnownEventType(string eventType);

    bool TryResolve(string eventType, int version, [NotNullWhen(true)] out Type? payloadType);
}

/// <summary>Explicit startup-configured registry of integration event contract payload types.</summary>
public sealed partial class IntegrationEventTypeRegistry : IIntegrationEventTypeRegistry
{
    private readonly Dictionary<IntegrationEventTypeKey, Type> _entries = [];
    private readonly HashSet<string> _knownEventTypes = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<IntegrationEventTypeKey, Type> Registrations => _entries;

    public IntegrationEventTypeRegistry Register<TEvent>(string eventType, int version = 1)
        where TEvent : class
        => Register(eventType, version, typeof(TEvent));

    public IntegrationEventTypeRegistry Register(string eventType, int version, Type payloadType)
    {
        string normalizedType = ValidateEventTypeName(eventType);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        ArgumentNullException.ThrowIfNull(payloadType);

        if (!payloadType.IsClass || payloadType.IsAbstract || payloadType.IsGenericTypeDefinition || payloadType == typeof(object))
        {
            throw new ArgumentException(
                $"Payload type '{payloadType.Name}' must be a concrete reference type.",
                nameof(payloadType));
        }

        var key = new IntegrationEventTypeKey(normalizedType, version);
        if (_entries.TryGetValue(key, out Type? existing))
        {
            if (existing == payloadType)
            {
                return this;
            }

            throw new InvalidOperationException(
                $"Integration event '{normalizedType}' v{version} is already registered to '{existing.Name}' (cannot re-register as '{payloadType.Name}').");
        }

        _entries.Add(key, payloadType);
        _knownEventTypes.Add(normalizedType);
        return this;
    }

    public bool IsKnownEventType(string eventType)
    {
        if (string.IsNullOrWhiteSpace(eventType))
        {
            return false;
        }

        return _knownEventTypes.Contains(eventType.Trim());
    }

    public bool TryResolve(string eventType, int version, [NotNullWhen(true)] out Type? payloadType)
    {
        if (string.IsNullOrWhiteSpace(eventType) || version < 1)
        {
            payloadType = null;
            return false;
        }

        return _entries.TryGetValue(new IntegrationEventTypeKey(eventType.Trim(), version), out payloadType);
    }

    public static string ValidateEventTypeName(string eventType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        string trimmed = eventType.Trim();

        if (!StableEventTypeRegex().IsMatch(trimmed) || trimmed.Length > 128)
        {
            throw new ArgumentException(
                $"Event type '{eventType}' must be a stable lowercase dot-separated contract name such as 'ordering.order-group-placed' (never a CLR or assembly-qualified type name).",
                nameof(eventType));
        }

        return trimmed;
    }

    [GeneratedRegex(@"^[a-z][a-z0-9-]*(\.[a-z0-9-]+)+$", RegexOptions.CultureInvariant)]
    private static partial Regex StableEventTypeRegex();
}
