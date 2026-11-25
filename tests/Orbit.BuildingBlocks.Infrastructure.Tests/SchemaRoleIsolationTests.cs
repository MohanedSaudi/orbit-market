using Dapper;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.BuildingBlocks.Infrastructure.Tests;

[Collection(PostgresTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class SchemaRoleIsolationTests(PostgresFixture fixture)
{
    private const string RoleAName = "orbit_module_a_role";
    private const string RoleAPassword = "role_a_secret_pass";
    private const string RoleBName = "orbit_module_b_role";
    private const string RoleBPassword = "role_b_secret_pass";

    [Fact]
    public async Task RoleA_QueryingModuleBSchema_RaisesPermissionDenied()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeProvider = new TestTimeProvider(new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero));

        await ProvisionModulesAsync(timeProvider, ct);

        var roleAConnectionString = fixture.BuildRoleConnectionString(RoleAName, RoleAPassword);
        await using var dataSourceA = NpgsqlDataSource.Create(roleAConnectionString);
        await using var connectionFactoryA = new NpgsqlConnectionFactory(dataSourceA);

        await using var readConnection = await connectionFactoryA.OpenReadConnectionAsync(ct);

        var exception = await Assert.ThrowsAsync<PostgresException>(() =>
            readConnection.QuerySingleAsync<int>("SELECT COUNT(*) FROM module_b.samples"));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
    }

    [Fact]
    public async Task RoleA_CanWriteWithEfCore_AndReadOwnSchemaWithDapperConnectionFactory()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeProvider = new TestTimeProvider(new DateTimeOffset(2026, 11, 25, 10, 5, 0, TimeSpan.Zero));

        await ProvisionModulesAsync(timeProvider, ct);

        var roleAConnectionString = fixture.BuildRoleConnectionString(RoleAName, RoleAPassword);
        var optionsA = new DbContextOptionsBuilder<ModuleADbContext>()
            .UseNpgsql(roleAConnectionString)
            .Options;

        var aggregate = SampleAggregate.Create("Cairo Market Item", timeProvider);
        await using (var contextA = new ModuleADbContext(optionsA, timeProvider))
        {
            contextA.Samples.Add(aggregate);
            await contextA.SaveChangesAsync(ct);
        }

        await using var writeDataSource = NpgsqlDataSource.Create(roleAConnectionString);
        await using var readDataSource = NpgsqlDataSource.Create(roleAConnectionString);
        await using var factory = new NpgsqlConnectionFactory(writeDataSource, readDataSource);

        await using var readConn = await factory.OpenReadConnectionAsync(ct);
        var name = await readConn.QuerySingleAsync<string>(
            "SELECT name FROM module_a.samples WHERE id = @Id",
            new { Id = aggregate.Id.Value });

        await using var writeConn = await factory.OpenWriteConnectionAsync(ct);
        var exists = await writeConn.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM module_a.samples WHERE id = @Id",
            new { Id = aggregate.Id.Value });

        Assert.Equal("Cairo Market Item", name);
        Assert.Equal(1, exists);
    }

    [Theory]
    [InlineData("module_a; DROP TABLE x;", "valid_role")]
    [InlineData("valid_schema", "bad-role")]
    [InlineData("Uppercase", "valid_role")]
    [InlineData("", "valid_role")]
    public async Task ModuleRoleProvisioner_RejectsInvalidIdentifiers(string schema, string roleName)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var adminConnection = await fixture.OpenAdminConnectionAsync(ct);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            ModuleRoleProvisioner.ProvisionAsync(
                adminConnection,
                new ModuleDatabaseProvisioningSpec(schema, roleName, "strong_pass"),
                ct));
    }

    private async Task ProvisionModulesAsync(TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        await using var adminConnection = await fixture.OpenAdminConnectionAsync(cancellationToken);

        await ModuleRoleProvisioner.ProvisionAsync(
            adminConnection,
            new ModuleDatabaseProvisioningSpec("module_a", RoleAName, RoleAPassword, GrantCreateOnSchema: false),
            cancellationToken);

        await ModuleRoleProvisioner.ProvisionAsync(
            adminConnection,
            new ModuleDatabaseProvisioningSpec("module_b", RoleBName, RoleBPassword, GrantCreateOnSchema: false),
            cancellationToken);

        await EnsureTablesForSchemaAsync(adminConnection, "module_a", timeProvider, cancellationToken);
        await EnsureTablesForSchemaAsync(adminConnection, "module_b", timeProvider, cancellationToken);
    }

    private async Task EnsureTablesForSchemaAsync(
        NpgsqlConnection adminConnection,
        string schema,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        await using var checkCmd = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = @schema AND table_name = 'samples')",
            adminConnection);
        checkCmd.Parameters.AddWithValue("schema", schema);
        var exists = (bool)(await checkCmd.ExecuteScalarAsync(cancellationToken))!;
        if (exists)
        {
            return;
        }

        if (schema == "module_a")
        {
            var options = new DbContextOptionsBuilder<ModuleADbContext>()
                .UseNpgsql(fixture.AdminConnectionString)
                .Options;
            await using var ctx = new ModuleADbContext(options, timeProvider);
            await TestSchemaBootstrapper.EnsureSchemaCreatedAsync(ctx, fixture.AdminConnectionString, cancellationToken);
        }
        else
        {
            var options = new DbContextOptionsBuilder<ModuleBDbContext>()
                .UseNpgsql(fixture.AdminConnectionString)
                .Options;
            await using var ctx = new ModuleBDbContext(options, timeProvider);
            await TestSchemaBootstrapper.EnsureSchemaCreatedAsync(ctx, fixture.AdminConnectionString, cancellationToken);
        }

        // Re-apply grants so newly created tables are accessible to the module's role and denied to PUBLIC.
        var roleName = schema == "module_a" ? RoleAName : RoleBName;
        var password = schema == "module_a" ? RoleAPassword : RoleBPassword;
        await ModuleRoleProvisioner.ProvisionAsync(
            adminConnection,
            new ModuleDatabaseProvisioningSpec(schema, roleName, password, GrantCreateOnSchema: false),
            cancellationToken);
    }
}
