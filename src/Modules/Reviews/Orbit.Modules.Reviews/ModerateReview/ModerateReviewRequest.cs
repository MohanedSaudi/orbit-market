using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Reviews.ModerateReview;

internal sealed record ModerateReviewRequest(
    Guid ReviewId,
    Guid ModeratorUserId,
    bool Approve,
    string? Reason) : ICommand<ModerateReviewResponse>;
