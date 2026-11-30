namespace Orbit.BuildingBlocks.Infrastructure.Observability;

/// <summary>Configuration options for Orbit shared logging, tracing, metrics, and health checks.</summary>
public sealed class OrbitObservabilityOptions
{
    public const string SectionName = "Observability";

    public string ServiceName { get; set; } = "Orbit";

    public string? ServiceVersion { get; set; }

    public bool EnableAspNetCoreInstrumentation { get; set; } = true;

    public bool EnableHttpClientInstrumentation { get; set; } = true;

    public bool EnableNpgsqlInstrumentation { get; set; } = true;

    public bool EnableRuntimeInstrumentation { get; set; } = true;

    public bool EnableConsoleJsonLogging { get; set; } = true;

    public string? OtlpEndpoint { get; set; }

    public string[] AdditionalActivitySources { get; set; } = [];

    public string[] AdditionalMeters { get; set; } = [];
}
