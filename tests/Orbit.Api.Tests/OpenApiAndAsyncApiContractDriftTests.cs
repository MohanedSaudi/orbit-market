using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Orbit.Api.Tests;

public sealed partial class OpenApiAndAsyncApiContractDriftTests
{
    private static readonly JsonSerializerOptions s_jsonOptions = new() { WriteIndented = true };
    [Fact]
    public void OpenApiSpec_MatchesAllOrbitApiEndpoints_WithZeroBreakingDrift()
    {
        string repoRoot = FindRepoRoot();
        string openApiPath = Path.Combine(repoRoot, "docs", "contracts", "openapi.json");

        using OrbitApiContractFactory factory = new();
        EndpointDataSource endpointDataSource = factory.Services.GetRequiredService<EndpointDataSource>();

        if (Environment.GetEnvironmentVariable("ORBIT_GENERATE_CONTRACTS") == "1")
        {
            WriteOpenApiSpec(openApiPath, endpointDataSource);
        }

        Assert.True(File.Exists(openApiPath), $"Missing OpenAPI contract file at {openApiPath}");

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(openApiPath));
        JsonElement root = doc.RootElement;

        Assert.True(root.TryGetProperty("openapi", out JsonElement versionEl));
        Assert.StartsWith("3.0.", versionEl.GetString() ?? string.Empty, StringComparison.Ordinal);
        Assert.True(root.TryGetProperty("paths", out JsonElement pathsEl));

        List<string> missingEndpoints = [];
        foreach (RouteEndpoint endpoint in endpointDataSource.Endpoints.OfType<RouteEndpoint>())
        {
            string rawPattern = endpoint.RoutePattern.RawText ?? string.Empty;
            if (string.IsNullOrWhiteSpace(rawPattern))
            {
                continue;
            }

            string normalizedPath = NormalizeOpenApiPath(rawPattern);
            IReadOnlyList<string> methods = endpoint.Metadata
                .GetMetadata<IHttpMethodMetadata>()?.HttpMethods
                ?? [];

            if (methods.Count == 0)
            {
                continue;
            }

            if (!pathsEl.TryGetProperty(normalizedPath, out JsonElement pathItem))
            {
                missingEndpoints.Add($"{string.Join(",", methods)} {normalizedPath}");
                continue;
            }

            foreach (string method in methods)
            {
                string lowerMethod = method.ToLowerInvariant();
                if (!pathItem.TryGetProperty(lowerMethod, out _))
                {
                    missingEndpoints.Add($"{method} {normalizedPath}");
                }
            }
        }

        Assert.True(
            missingEndpoints.Count == 0,
            $"OpenAPI contract drift detected. Missing endpoints in docs/contracts/openapi.json:{Environment.NewLine}{string.Join(Environment.NewLine, missingEndpoints)}");
    }

    [Fact]
    public void AsyncApiSpec_MatchesAllModuleIntegrationEvents_WithZeroBreakingDrift()
    {
        string repoRoot = FindRepoRoot();
        string asyncApiPath = Path.Combine(repoRoot, "docs", "contracts", "asyncapi.yaml");

        IEnumerable<Assembly> contractAssemblies = LoadContractAssemblies();
        List<Type> integrationEventTypes =
        [
            .. contractAssemblies
                .SelectMany(static a => a.GetExportedTypes())
                .Where(static t => t is { IsClass: true, IsAbstract: false }
                    && t.Namespace is not null
                    && t.Namespace.Contains(".IntegrationEvents", StringComparison.Ordinal))
                .OrderBy(static t => t.FullName, StringComparer.Ordinal),
        ];

        if (Environment.GetEnvironmentVariable("ORBIT_GENERATE_CONTRACTS") == "1")
        {
            WriteAsyncApiSpec(asyncApiPath, integrationEventTypes);
        }

        Assert.True(File.Exists(asyncApiPath), $"Missing AsyncAPI contract file at {asyncApiPath}");

        string yamlContent = File.ReadAllText(asyncApiPath);
        Assert.Contains("asyncapi:", yamlContent, StringComparison.Ordinal);
        Assert.Contains("channels:", yamlContent, StringComparison.Ordinal);
        Assert.Contains("components:", yamlContent, StringComparison.Ordinal);

        Assert.NotEmpty(integrationEventTypes);

        List<string> missingContracts = [];
        foreach (Type eventType in integrationEventTypes)
        {
            if (!yamlContent.Contains($"{eventType.Name}:", StringComparison.Ordinal))
            {
                missingContracts.Add($"Event schema missing: {eventType.FullName}");
                continue;
            }

            foreach (PropertyInfo prop in eventType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!yamlContent.Contains($"{prop.Name}:", StringComparison.Ordinal))
                {
                    missingContracts.Add($"Property missing: {eventType.Name}.{prop.Name}");
                }
            }
        }

        Assert.True(
            missingContracts.Count == 0,
            $"AsyncAPI contract drift detected in docs/contracts/asyncapi.yaml:{Environment.NewLine}{string.Join(Environment.NewLine, missingContracts)}");
    }

    private static void WriteOpenApiSpec(string openApiPath, EndpointDataSource endpointDataSource)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(openApiPath)!);
        SortedDictionary<string, SortedDictionary<string, object>> paths = new(StringComparer.Ordinal);

        foreach (RouteEndpoint endpoint in endpointDataSource.Endpoints.OfType<RouteEndpoint>())
        {
            string rawPattern = endpoint.RoutePattern.RawText ?? string.Empty;
            if (string.IsNullOrWhiteSpace(rawPattern))
            {
                continue;
            }

            string normalizedPath = NormalizeOpenApiPath(rawPattern);
            IReadOnlyList<string> methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [];
            if (methods.Count == 0)
            {
                continue;
            }

            if (!paths.TryGetValue(normalizedPath, out SortedDictionary<string, object>? pathItem))
            {
                pathItem = new SortedDictionary<string, object>(StringComparer.Ordinal);
                paths[normalizedPath] = pathItem;
            }

            string tag = normalizedPath.Split('/', StringSplitOptions.RemoveEmptyEntries).Skip(2).FirstOrDefault() ?? "platform";
            foreach (string method in methods)
            {
                string lower = method.ToLowerInvariant();
                pathItem[lower] = new Dictionary<string, object>
                {
                    ["tags"] = new[] { tag },
                    ["operationId"] = $"{lower}_{normalizedPath.Trim('/').Replace('/', '_').Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal)}",
                    ["responses"] = new Dictionary<string, object>
                    {
                        ["200"] = new Dictionary<string, object> { ["description"] = "Success" },
                        ["400"] = new Dictionary<string, object> { ["description"] = "Validation error (ProblemDetails)" },
                        ["401"] = new Dictionary<string, object> { ["description"] = "Unauthorized" },
                        ["403"] = new Dictionary<string, object> { ["description"] = "Forbidden" },
                    },
                };
            }
        }

        Dictionary<string, object> doc = new()
        {
            ["openapi"] = "3.0.3",
            ["info"] = new Dictionary<string, object>
            {
                ["title"] = "Orbit Market API",
                ["version"] = "1.0.0",
                ["description"] = "Release 1 HTTP API contract generated from Orbit.Api endpoints.",
            },
            ["paths"] = paths,
        };

        string json = JsonSerializer.Serialize(doc, s_jsonOptions);
        File.WriteAllText(openApiPath, json + Environment.NewLine, System.Text.Encoding.UTF8);
    }

    private static void WriteAsyncApiSpec(string asyncApiPath, List<Type> eventTypes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(asyncApiPath)!);
        System.Text.StringBuilder sb = new();
        sb.AppendLine("asyncapi: '2.6.0'");
        sb.AppendLine("info:");
        sb.AppendLine("  title: Orbit Market Integration Events");
        sb.AppendLine("  version: '1.0.0'");
        sb.AppendLine("  description: Release 1 RabbitMQ integration event contracts generated from Orbit.Modules.*.Contracts.");
        sb.AppendLine("channels:");

        foreach (Type et in eventTypes)
        {
            string moduleName = et.Namespace!.Split('.')[2].ToLowerInvariant();
            sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"  orbit.{moduleName}/{et.Name}:");
            sb.AppendLine("    publish:");
            sb.AppendLine("      message:");
            sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"        $ref: '#/components/messages/{et.Name}'");
        }

        sb.AppendLine("components:");
        sb.AppendLine("  messages:");
        foreach (Type et in eventTypes)
        {
            sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"    {et.Name}:");
            sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"      name: {et.Name}");
            sb.AppendLine("      payload:");
            sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"        $ref: '#/components/schemas/{et.Name}'");
        }

        sb.AppendLine("  schemas:");
        sb.AppendLine("    EventEnvelope:");
        sb.AppendLine("      type: object");
        sb.AppendLine("      properties:");
        sb.AppendLine("        EventId: { type: string, format: uuid }");
        sb.AppendLine("        Type: { type: string }");
        sb.AppendLine("        Version: { type: integer }");
        sb.AppendLine("        OccurredAt: { type: string, format: date-time }");
        sb.AppendLine("        CorrelationId: { type: string }");
        sb.AppendLine("        CausationId: { type: string }");
        sb.AppendLine("        TraceParent: { type: string }");
        sb.AppendLine("        AggregateId: { type: string }");
        sb.AppendLine("        AggregateVersion: { type: integer }");

        foreach (Type et in eventTypes)
        {
            sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"    {et.Name}:");
            sb.AppendLine("      type: object");
            sb.AppendLine("      properties:");
            foreach (PropertyInfo prop in et.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"        {prop.Name}: {{ type: {MapYamlType(prop.PropertyType)} }}");
            }
        }

        File.WriteAllText(asyncApiPath, sb.ToString(), System.Text.Encoding.UTF8);
    }

    private static string MapYamlType(Type t)
    {
        Type u = Nullable.GetUnderlyingType(t) ?? t;
        if (u == typeof(bool))
        {
            return "boolean";
        }

        if (u == typeof(int) || u == typeof(long))
        {
            return "integer";
        }

        if (u == typeof(decimal) || u == typeof(double) || u == typeof(float))
        {
            return "number";
        }

        if (u.IsArray || (u.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(u) && u != typeof(string)))
        {
            return "array";
        }

        if (u == typeof(string) || u == typeof(Guid) || u == typeof(DateTimeOffset) || u == typeof(DateTime) || u.IsEnum)
        {
            return "string";
        }

        return "object";
    }

    private static string NormalizeOpenApiPath(string rawPattern)
    {
        string withLeadingSlash = rawPattern.StartsWith('/') ? rawPattern : "/" + rawPattern;
        return RouteConstraintRegex().Replace(withLeadingSlash, "{$1}");
    }

    private static IEnumerable<Assembly> LoadContractAssemblies()
    {
        string baseDir = AppContext.BaseDirectory;
        foreach (string dllPath in Directory.EnumerateFiles(baseDir, "Orbit.Modules.*.Contracts.dll"))
        {
            AssemblyName assemblyName = AssemblyName.GetAssemblyName(dllPath);
            if (AppDomain.CurrentDomain.GetAssemblies().All(a => !string.Equals(a.GetName().Name, assemblyName.Name, StringComparison.Ordinal)))
            {
                Assembly.Load(assemblyName);
            }
        }

        return AppDomain.CurrentDomain.GetAssemblies()
            .Where(static a => a.GetName().Name?.StartsWith("Orbit.Modules.", StringComparison.Ordinal) == true
                && a.GetName().Name?.EndsWith(".Contracts", StringComparison.Ordinal) == true);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Orbit.slnx")) || File.Exists(Path.Combine(dir.FullName, "Directory.Packages.props")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root from AppContext.BaseDirectory.");
    }

    [GeneratedRegex(@"\{([^}:]+):[^}]+\}")]
    private static partial Regex RouteConstraintRegex();

    private sealed class OrbitApiContractFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting(
                "ConnectionStrings:orbit",
                "Host=127.0.0.1;Port=5432;Database=orbit_contract_check;Username=orbit;Password=orbit");
            builder.UseSetting(
                "ConnectionStrings:orbit_jobs",
                "Host=127.0.0.1;Port=5432;Database=orbit_jobs_check;Username=orbit;Password=orbit");
            builder.UseSetting(
                "ConnectionStrings:redis",
                "127.0.0.1:6379,abortConnect=false,connectTimeout=100");
        }
    }
}
