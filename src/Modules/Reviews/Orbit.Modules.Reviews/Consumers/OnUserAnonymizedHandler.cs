using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.Persistence;

namespace Orbit.Modules.Reviews.Consumers;

internal sealed class OnUserAnonymizedHandler(
    IReviewsRepository repository,
    TimeProvider timeProvider,
    ILogger<OnUserAnonymizedHandler> logger)
    : IIntegrationEventHandler<UserAnonymizedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<UserAnonymizedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid userId = context.Message.UserId;
        if (userId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("UserAnonymized event contains an empty UserId.");
        }

        using Activity? activity = ReviewsTelemetry.ActivitySource.StartActivity("reviews.consume.user_anonymized");
        activity?.SetTag("orbit.event_id", context.EventId);

        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        IReadOnlyList<Review> reviews = await repository.GetByBuyerIdAsync(userId, cancellationToken).ConfigureAwait(false);
        foreach (Review review in reviews)
        {
            review.Anonymize(nowUtc);
        }

        IReadOnlyList<DeliveredOrderLine> deliveredLines = await repository
            .GetDeliveredLinesByBuyerIdAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        foreach (DeliveredOrderLine line in deliveredLines)
        {
            line.ClearBuyerReference();
        }

        if (reviews.Count > 0 || deliveredLines.Count > 0)
        {
            Result saveResult = await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (saveResult.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(saveResult.Error.Description);
            }
        }

        ReviewsTelemetry.UsersAnonymized.Add(1);
        ReviewsTelemetry.UserReviewsAnonymized(logger, reviews.Count, deliveredLines.Count, userId);
    }
}
