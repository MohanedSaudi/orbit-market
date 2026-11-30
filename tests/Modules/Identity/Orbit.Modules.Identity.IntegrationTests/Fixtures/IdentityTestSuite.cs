namespace Orbit.Modules.Identity.IntegrationTests.Fixtures;

public static class IdentityTestSuite
{
    public const string Name = "Identity Security Integration Suite";
}

[CollectionDefinition(IdentityTestSuite.Name)]
public sealed class IdentityTestSuiteDefinition : ICollectionFixture<IdentityTestFixture>;
