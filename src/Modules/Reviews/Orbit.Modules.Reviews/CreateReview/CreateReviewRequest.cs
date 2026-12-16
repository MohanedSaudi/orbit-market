using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Reviews.CreateReview;

internal sealed record CreateReviewRequest(
    Guid BuyerId,
    Guid OrderLineId,
    int Rating,
    string? Title,
    string Body,
    string? AuthorDisplayName = null) : ICommand<CreateReviewResponse>;
