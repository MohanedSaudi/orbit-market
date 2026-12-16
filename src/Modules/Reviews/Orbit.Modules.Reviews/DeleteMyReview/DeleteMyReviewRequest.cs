using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Reviews.DeleteMyReview;

internal sealed record DeleteMyReviewRequest(Guid ReviewId, Guid ActorUserId) : ICommand<DeleteMyReviewResponse>;
