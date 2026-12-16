using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Reviews.GetRatingSummary;

internal sealed record GetRatingSummaryRequest(Guid ProductId) : IQuery<GetRatingSummaryResponse>;
