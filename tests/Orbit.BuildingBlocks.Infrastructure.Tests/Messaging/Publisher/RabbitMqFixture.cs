using RabbitMQ.Client;

using Testcontainers.RabbitMq;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Messaging.Publisher;

public static class MessagingPublisherTestSuite
{
    public const string Name = "Messaging Publisher Integration";
}

[CollectionDefinition(MessagingPublisherTestSuite.Name)]
public sealed class MessagingPublisherTestSuiteDefinition
    : ICollectionFixture<PostgresFixture>, ICollectionFixture<RabbitMqFixture>
{
}

public sealed class RabbitMqFixture : IAsyncLifetime
{
    private readonly RabbitMqContainer _container = new RabbitMqBuilder("rabbitmq:4.0-alpine")
        .WithUsername("orbit")
        .WithPassword("orbit_test_pass")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public async Task<IConnection> CreateConnectionAsync(CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory
        {
            Uri = new Uri(ConnectionString)
        };

        return await factory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
    }
}
