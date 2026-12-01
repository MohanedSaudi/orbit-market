namespace Orbit.Modules.Vendors.IntegrationTests.Fixtures;

public static class VendorsIntegrationSuite
{
    public const string Name = "Vendors PostgreSQL + RabbitMQ Integration";
}

[CollectionDefinition(VendorsIntegrationSuite.Name)]
public sealed class VendorsIntegrationSuiteDefinition : ICollectionFixture<VendorsIntegrationFixture>;
