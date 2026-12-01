namespace Orbit.Modules.Catalog.IntegrationTests.Fixtures;

public static class CatalogIntegrationSuite
{
    public const string Name = "Catalog PostgreSQL + RabbitMQ Integration";
}

[CollectionDefinition(CatalogIntegrationSuite.Name)]
public sealed class CatalogIntegrationSuiteDefinition : ICollectionFixture<CatalogIntegrationFixture>;
