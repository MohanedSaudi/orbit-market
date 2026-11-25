using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.Worker.Outbox;

/// <summary>
/// Registers a module's PostgreSQL schema and connection factory for outbox polling.
/// Identifiers are strictly validated so schema names are never derived from untrusted input.
/// </summary>
public sealed class OutboxSchemaRegistration
{
    public OutboxSchemaRegistration(
        string module,
        string schema,
        IDbConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        Module = MessagingIdentifiers.ValidateModuleName(module);
        Schema = MessagingIdentifiers.ValidateSchemaName(schema);
        ConnectionFactory = connectionFactory;
    }

    public string Module { get; }

    public string Schema { get; }

    public IDbConnectionFactory ConnectionFactory { get; }
}
