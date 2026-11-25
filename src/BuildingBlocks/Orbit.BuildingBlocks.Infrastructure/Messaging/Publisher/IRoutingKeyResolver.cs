using System.Text.RegularExpressions;

using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

/// <summary>Resolves RabbitMQ module topic exchanges and routing keys for published integration events.</summary>
public interface IRoutingKeyResolver
{
    string ResolveExchange(string moduleName);

    string ResolveRoutingKey(string moduleName, IntegrationEventEnvelope envelope, string? explicitRoutingKey = null);
}

/// <summary>Default resolver mapping module <c>m</c> to topic exchange <c>orbit.m</c> and defaulting routing key to <see cref="IntegrationEventEnvelope.Type"/>.</summary>
public sealed class DefaultRoutingKeyResolver : IRoutingKeyResolver
{
    public string ResolveExchange(string moduleName)
    {
        string normalized = MessagingIdentifiers.ValidateModuleName(moduleName);
        return $"orbit.{normalized}";
    }

    public string ResolveRoutingKey(string moduleName, IntegrationEventEnvelope envelope, string? explicitRoutingKey = null)
    {
        _ = MessagingIdentifiers.ValidateModuleName(moduleName);
        ArgumentNullException.ThrowIfNull(envelope);

        string candidate = string.IsNullOrWhiteSpace(explicitRoutingKey)
            ? envelope.Type
            : explicitRoutingKey.Trim();

        ArgumentException.ThrowIfNullOrWhiteSpace(candidate);
        return candidate;
    }
}

/// <summary>Strict identifier validation for RabbitMQ modules, queues, and PostgreSQL schema names.</summary>
public static partial class MessagingIdentifiers
{
    public static string ValidateModuleName(string module)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(module);
        string trimmed = module.Trim();
        if (!ModuleNameRegex().IsMatch(trimmed))
        {
            throw new ArgumentException(
                $"Module name '{module}' must match ^[a-z][a-z0-9_-]{{0,63}}$.",
                nameof(module));
        }

        return trimmed;
    }

    public static string ValidateSchemaName(string schema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        string trimmed = schema.Trim();
        if (!SchemaNameRegex().IsMatch(trimmed))
        {
            throw new ArgumentException(
                $"PostgreSQL schema name '{schema}' must match ^[a-z][a-z0-9_]{{0,62}}$.",
                nameof(schema));
        }

        return trimmed;
    }

    public static string ValidateQueueName(string queueName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);
        string trimmed = queueName.Trim();
        if (!QueueNameRegex().IsMatch(trimmed))
        {
            throw new ArgumentException(
                $"Queue name '{queueName}' must match ^[a-z][a-z0-9._-]{{0,199}}$.",
                nameof(queueName));
        }

        return trimmed;
    }

    [GeneratedRegex("^[a-z][a-z0-9_-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex ModuleNameRegex();

    [GeneratedRegex("^[a-z][a-z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex SchemaNameRegex();

    [GeneratedRegex("^[a-z][a-z0-9._-]{0,199}$", RegexOptions.CultureInvariant)]
    private static partial Regex QueueNameRegex();
}
