using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reporting.RebuildProjection;

internal sealed class RebuildProjectionHandler(
    IReportingProjectionRebuilder rebuilder,
    ILogger<RebuildProjectionHandler> logger)
    : ICommandHandler<RebuildProjectionRequest, RebuildProjectionResponse>
{
    public async Task<Result<RebuildProjectionResponse>> HandleAsync(
        RebuildProjectionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.rebuild_projection");

        if (!ReportingProjectionTargets.TryNormalize(request.ProjectionName, out string normalizedTarget))
        {
            return Error.Validation(
                "Reporting.UnknownProjection",
                $"Projection '{request.ProjectionName}' is not a known rebuildable reporting projection.");
        }

        activity?.SetTag("orbit.reporting.projection", normalizedTarget);

        RebuildProjectionResponse response = await rebuilder
            .RebuildAsync(normalizedTarget, cancellationToken)
            .ConfigureAwait(false);

        activity?.SetTag("orbit.reporting.events_replayed", response.EventsReplayed);
        ReportingTelemetry.RecordRebuilt(normalizedTarget, response.EventsReplayed);
        ReportingTelemetry.ProjectionRebuilt(logger, normalizedTarget, response.EventsReplayed, response.RebuiltAtUtc);

        return Result.Success(response);
    }
}
