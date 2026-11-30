using System.Text.RegularExpressions;

using ArchUnitNET.Fluent;

using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Orbit.ArchitectureTests;

[Collection(ArchitectureTestSuite.Name)]
public sealed class LayerDependencyTests(ArchitectureFixture fixture)
{
    private static readonly string[] ForbiddenDomainPackagePrefixes =
    [
        "Microsoft.EntityFrameworkCore",
        "Npgsql",
        "Dapper",
        "RabbitMQ",
        "Hangfire",
        "StackExchange.Redis",
        "Yarp",
        "Microsoft.AspNetCore",
    ];

    [Fact]
    public void Domain_ShouldOnlyReference_BuildingBlocksDomain()
    {
        List<string> violations = [];

        foreach (SourceProject project in fixture.SourceProjects)
        {
            if (string.Equals(project.Name, "Orbit.BuildingBlocks.Domain", StringComparison.Ordinal))
            {
                violations.AddRange(project.ProjectReferences
                    .Where(reference => reference.StartsWith("Orbit.", StringComparison.Ordinal))
                    .Select(reference => $"{project.Name} references forbidden project {reference}"));
            }
            else if (project.Name.EndsWith(".Domain", StringComparison.Ordinal))
            {
                violations.AddRange(project.ProjectReferences
                    .Where(reference => !string.Equals(reference, "Orbit.BuildingBlocks.Domain", StringComparison.Ordinal))
                    .Select(reference => $"{project.Name} references forbidden project {reference}"));
            }
            else
            {
                continue;
            }

            violations.AddRange(project.PackageReferences
                .Where(package => ForbiddenDomainPackagePrefixes.Any(prefix =>
                    package.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                .Select(package => $"{project.Name} references forbidden package {package}"));
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));

        IArchRule buildingBlocksDomainRule = Types()
            .That().ResideInAssemblyMatching(@"^Orbit\.BuildingBlocks\.Domain(?:,|$)")
            .Should().NotDependOnAnyTypesThat().ResideInAssemblyMatching(@"^Orbit\.(?!BuildingBlocks\.Domain(?:,|$))")
            .WithoutRequiringPositiveResults();

        fixture.CheckRule(buildingBlocksDomainRule);

        foreach (var assembly in fixture.ProductionAssemblies.Where(a =>
            a.GetName().Name is { } name &&
            name.StartsWith("Orbit.Modules.", StringComparison.Ordinal) &&
            name.EndsWith(".Domain", StringComparison.Ordinal)))
        {
            string escapedSelfSuffix = Regex.Escape(assembly.GetName().Name!["Orbit.".Length..]);
            IArchRule moduleDomainRule = Types()
                .That().ResideInAssembly(assembly)
                .Should().NotDependOnAnyTypesThat()
                .ResideInAssemblyMatching($@"^Orbit\.(?!BuildingBlocks\.Domain(?:,|$)|{escapedSelfSuffix}(?:,|$))")
                .WithoutRequiringPositiveResults();

            fixture.CheckRule(moduleDomainRule);
        }
    }

    [Fact]
    public void Application_ShouldNotReference_Infrastructure()
    {
        List<string> violations =
        [
            .. from project in fixture.SourceProjects
               where project.Name.EndsWith(".Application", StringComparison.Ordinal)
               from reference in project.ProjectReferences
               where reference.EndsWith(".Infrastructure", StringComparison.Ordinal)
               select $"{project.Name} references forbidden Infrastructure project {reference}",
        ];

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));

        IArchRule rule = Types()
            .That().ResideInAssemblyMatching(@"\.Application(?:,|$)")
            .Should().NotDependOnAnyTypesThat().ResideInAssemblyMatching(@"\.Infrastructure(?:,|$)")
            .WithoutRequiringPositiveResults();

        fixture.CheckRule(rule);
    }

    [Fact]
    public void Presentation_ShouldNotReference_DomainOrInfrastructure()
    {
        List<string> violations =
        [
            .. from project in fixture.SourceProjects
               where project.Name.EndsWith(".Presentation", StringComparison.Ordinal)
               from reference in project.ProjectReferences
               where reference.EndsWith(".Domain", StringComparison.Ordinal)
                     || reference.EndsWith(".Infrastructure", StringComparison.Ordinal)
               select $"{project.Name} references forbidden project {reference}",
        ];

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));

        // Presentation endpoints map Result/Error from Orbit.BuildingBlocks.Domain via IDispatcher and ProblemDetailsMapper,
        // but must never depend on any module's Domain assembly or any Infrastructure assembly.
        IArchRule rule = Types()
            .That().ResideInAssemblyMatching(@"\.Presentation(?:,|$)")
            .Should().NotDependOnAnyTypesThat().ResideInAssemblyMatching(@"(?:^Orbit\.Modules\.[^.,]+\.Domain|\.Infrastructure)(?:,|$)")
            .WithoutRequiringPositiveResults();

        fixture.CheckRule(rule);
    }
}
