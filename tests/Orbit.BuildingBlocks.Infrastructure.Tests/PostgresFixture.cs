using Npgsql;

using Testcontainers.PostgreSql;

namespace Orbit.BuildingBlocks.Infrastructure.Tests;

public static class PostgresTestSuite
{
    public const string Name = "PostgreSQL 18 Integration";
}

[CollectionDefinition(PostgresTestSuite.Name)]
public sealed class PostgresTestSuiteDefinition : ICollectionFixture<PostgresFixture>
{
}

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("orbit_test")
        .WithUsername("orbit_admin")
        .WithPassword("orbit_admin_pass")
        .Build();

    public string AdminConnectionString => _container.GetConnectionString();

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public string BuildRoleConnectionString(string roleName, string password)
    {
        var builder = new NpgsqlConnectionStringBuilder(AdminConnectionString)
        {
            Username = roleName,
            Password = password,
            Pooling = false
        };

        return builder.ConnectionString;
    }

    public async Task<NpgsqlConnection> OpenAdminConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }
}
