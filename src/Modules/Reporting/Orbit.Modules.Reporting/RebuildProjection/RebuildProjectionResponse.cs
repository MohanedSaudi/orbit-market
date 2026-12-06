namespace Orbit.Modules.Reporting.RebuildProjection;

internal sealed record RebuildProjectionResponse(
    string ProjectionName,
    IReadOnlyList<string> RebuiltProjections,
    int EventsReplayed,
    DateTimeOffset RebuiltAtUtc);
