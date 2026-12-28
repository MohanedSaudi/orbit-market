using System.Reflection;
using System.Xml.Linq;

using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Loader;

using Assembly = System.Reflection.Assembly;
using Type = System.Type;

namespace Orbit.ArchitectureTests;

[CollectionDefinition(Name)]
public sealed class ArchitectureTestSuite : ICollectionFixture<ArchitectureFixture>
{
    public const string Name = "Architecture";
}

public sealed record SourceProject(
    string Name,
    string RelativePath,
    string FullPath,
    IReadOnlyList<string> ProjectReferences,
    IReadOnlyList<string> PackageReferences);

public sealed class ArchitectureFixture
{
    private const string TestingProjectName = "Orbit.BuildingBlocks.Testing";
    private const string ModulesPrefix = "Orbit.Modules.";

    public ArchitectureFixture()
    {
        RepositoryRoot = FindRepositoryRoot();
        CentralPackageVersions = LoadCentralPackageVersions(RepositoryRoot);
        SourceProjects = DiscoverSourceProjects(RepositoryRoot);
        ProductionAssemblies = LoadProductionAssemblies(SourceProjects);
        Architecture = new ArchLoader()
            .LoadAssemblies([.. ProductionAssemblies])
            .Build();
    }

    public string RepositoryRoot { get; }

    public IReadOnlyList<string> CentralPackageVersions { get; }

    public IReadOnlyList<SourceProject> SourceProjects { get; }

    public IReadOnlyList<Assembly> ProductionAssemblies { get; }

    public Architecture Architecture { get; }

    public void CheckRule(IArchRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        EvaluationResult[] failures = [.. rule.Evaluate(Architecture).Where(result => !result.Passed)];
        if (failures.Length == 0)
        {
            return;
        }

        string details = string.Join(
            Environment.NewLine,
            failures.Select(failure => failure.EvaluatedObject is ICanBeAnalyzed analyzed
                ? $"{analyzed.FullName}: {failure.Description}"
                : $"{failure.EvaluatedObject}: {failure.Description}"));
        Assert.Fail(details);
    }

    public static bool TryParseModule(string projectOrAssemblyName, out string moduleName, out string? layer)
    {
        if (!projectOrAssemblyName.StartsWith(ModulesPrefix, StringComparison.Ordinal))
        {
            moduleName = string.Empty;
            layer = null;
            return false;
        }

        string remainder = projectOrAssemblyName[ModulesPrefix.Length..];
        int dotIndex = remainder.IndexOf('.', StringComparison.Ordinal);
        if (dotIndex < 0)
        {
            moduleName = remainder;
            layer = null;
            return moduleName.Length > 0;
        }

        moduleName = remainder[..dotIndex];
        layer = remainder[(dotIndex + 1)..];
        return moduleName.Length > 0;
    }

    public static IReadOnlyList<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return [.. ex.Types.Where(type => type is not null).Cast<Type>()];
        }
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "src")) &&
                File.Exists(Path.Combine(current.FullName, "Directory.Packages.props")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("Could not locate Orbit repository root from " + AppContext.BaseDirectory);
    }

    private static List<string> LoadCentralPackageVersions(string repoRoot)
    {
        string propsPath = Path.Combine(repoRoot, "Directory.Packages.props");
        XDocument doc = XDocument.Load(propsPath);
        return
        [
            .. doc.Descendants("PackageVersion")
                .Select(element => element.Attribute("Include")?.Value)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Cast<string>(),
        ];
    }

    private static List<SourceProject> DiscoverSourceProjects(string repoRoot)
    {
        string srcRoot = Path.Combine(repoRoot, "src");
        List<SourceProject> projects = [];

        foreach (string csprojPath in Directory.EnumerateFiles(srcRoot, "*.csproj", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(repoRoot, csprojPath);
            if (relativePath.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                relativePath.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string projectName = Path.GetFileNameWithoutExtension(csprojPath);
            if (string.Equals(projectName, TestingProjectName, StringComparison.Ordinal))
            {
                continue;
            }

            XDocument doc = XDocument.Load(csprojPath);
            List<string> projectReferences =
            [
                .. doc.Descendants("ProjectReference")
                    .Select(element => element.Attribute("Include")?.Value)
                    .Where(include => !string.IsNullOrWhiteSpace(include))
                    .Select(include => Path.GetFileNameWithoutExtension(include!.Replace('\\', '/'))),
            ];

            List<string> packageReferences =
            [
                .. doc.Descendants("PackageReference")
                    .Select(element => element.Attribute("Include")?.Value)
                    .Where(include => !string.IsNullOrWhiteSpace(include))
                    .Cast<string>(),
            ];

            projects.Add(new SourceProject(projectName, relativePath, csprojPath, projectReferences, packageReferences));
        }

        return projects;
    }

    internal static List<Assembly> LoadProductionAssemblies(
        IReadOnlyList<SourceProject> projects,
        string? buildConfig = null,
        Func<SourceProject, string, string?>? pathResolver = null)
    {
        string config = buildConfig ?? DetectBuildConfiguration();
        Dictionary<string, Assembly> loadedByName = AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => !assembly.IsDynamic && assembly.GetName().Name is not null)
            .GroupBy(assembly => assembly.GetName().Name!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        List<Assembly> assemblies = [];
        List<string> missing = [];

        foreach (SourceProject project in projects)
        {
            if (loadedByName.TryGetValue(project.Name, out Assembly? existing))
            {
                assemblies.Add(existing);
                continue;
            }

            string? assemblyPath = (pathResolver ?? ResolveAssemblyPath)(project, config);
            if (assemblyPath is null)
            {
                missing.Add($"{project.Name} (bin/{config}/)");
                continue;
            }

            Assembly loaded = Assembly.LoadFrom(assemblyPath);
            loadedByName[project.Name] = loaded;
            assemblies.Add(loaded);
        }

        return missing.Count == 0
            ? assemblies
            : throw new InvalidOperationException($"Missing built production assemblies (run dotnet build): {string.Join(", ", missing)}");
    }

    private static string DetectBuildConfiguration()
    {
#if DEBUG
        return "Debug";
#else
        return "Release";
#endif
    }

    private static string? ResolveAssemblyPath(SourceProject project, string buildConfig)
    {
        string localCopy = Path.Combine(AppContext.BaseDirectory, project.Name + ".dll");
        if (File.Exists(localCopy))
        {
            return localCopy;
        }

        string? projectDir = Path.GetDirectoryName(project.FullPath);
        if (projectDir is null)
        {
            return null;
        }

        string configBinDir = Path.Combine(projectDir, "bin", buildConfig);
        if (!Directory.Exists(configBinDir))
        {
            return null;
        }

        return Directory.EnumerateFiles(configBinDir, project.Name + ".dll", SearchOption.AllDirectories)
            .FirstOrDefault();
    }
}
