using Orbit.BuildingBlocks.Domain;

namespace Orbit.Api.Admin;

internal interface IDlqReplayService
{
    Task<Result<DlqReplayResult>> ReplayAsync(
        DlqReplayCommand command,
        CancellationToken cancellationToken);
}
