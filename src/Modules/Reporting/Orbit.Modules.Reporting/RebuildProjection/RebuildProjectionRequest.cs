using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Reporting.RebuildProjection;

internal sealed record RebuildProjectionRequest(string ProjectionName) : ICommand<RebuildProjectionResponse>;
