using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Reviews;

internal static partial class ReviewsTelemetry
{
    public const string SourceName = "Orbit.Modules.Reviews";

    private static readonly Meter MeterInstance = new(SourceName);

    public static readonly ActivitySource ActivitySource = new(SourceName);

    public static readonly Counter<long> ReviewsSubmitted = MeterInstance.CreateCounter<long>(
        "orbit.reviews.submitted",
        unit: "{review}",
        description: "Count of verified buyer reviews submitted into moderation.");

    public static readonly Counter<long> ReviewsModerated = MeterInstance.CreateCounter<long>(
        "orbit.reviews.moderated",
        unit: "{review}",
        description: "Count of reviews moderated (approved or rejected).");

    public static readonly Counter<long> ReviewsDeleted = MeterInstance.CreateCounter<long>(
        "orbit.reviews.deleted",
        unit: "{review}",
        description: "Count of buyer reviews deleted by their author.");

    public static readonly Counter<long> UsersAnonymized = MeterInstance.CreateCounter<long>(
        "orbit.reviews.users_anonymized",
        unit: "{user}",
        description: "Count of UserAnonymized events applied in Reviews.");

    public static readonly Counter<long> DeliveredLinesRecorded = MeterInstance.CreateCounter<long>(
        "orbit.reviews.delivered_lines.recorded",
        unit: "{line}",
        description: "Count of delivered order lines recorded from ShipmentDelivered events.");

    public static void RecordSubmitted(int rating)
        => ReviewsSubmitted.Add(1, new KeyValuePair<string, object?>("orbit.reviews.rating", rating));

    public static void RecordModerated(string decision)
        => ReviewsModerated.Add(1, new KeyValuePair<string, object?>("orbit.reviews.decision", decision));

    [LoggerMessage(
        EventId = 6501,
        Level = LogLevel.Information,
        Message = "Submitted review {ReviewId} for product {ProductId} on order line {OrderLineId} (rating={Rating}).")]
    public static partial void ReviewSubmitted(
        ILogger logger,
        Guid reviewId,
        Guid productId,
        Guid orderLineId,
        int rating);

    [LoggerMessage(
        EventId = 6502,
        Level = LogLevel.Information,
        Message = "Moderated review {ReviewId} to {Status} by {ModeratorUserId}.")]
    public static partial void ReviewModerated(
        ILogger logger,
        Guid reviewId,
        ReviewStatus status,
        Guid moderatorUserId);

    [LoggerMessage(
        EventId = 6503,
        Level = LogLevel.Information,
        Message = "Deleted review {ReviewId} by author {ActorUserId}.")]
    public static partial void ReviewDeleted(ILogger logger, Guid reviewId, Guid actorUserId);

    [LoggerMessage(
        EventId = 6504,
        Level = LogLevel.Information,
        Message = "Recorded {LineCount} delivered order lines for sub-order {SubOrderId}.")]
    public static partial void DeliveredLinesMaterialized(ILogger logger, int lineCount, Guid subOrderId);

    [LoggerMessage(
        EventId = 6505,
        Level = LogLevel.Information,
        Message = "Anonymized {ReviewCount} reviews and cleared {LineCount} delivered lines for user {UserId}.")]
    public static partial void UserReviewsAnonymized(ILogger logger, int reviewCount, int lineCount, Guid userId);

    [LoggerMessage(
        EventId = 6506,
        Level = LogLevel.Debug,
        Message = "Listed {Count} reviews for product {ProductId}.")]
    public static partial void ProductReviewsListed(ILogger logger, int count, Guid productId);

    [LoggerMessage(
        EventId = 6507,
        Level = LogLevel.Debug,
        Message = "Rating summary for product {ProductId}: avg={AverageRating}, count={ReviewCount}.")]
    public static partial void RatingSummaryServed(
        ILogger logger,
        Guid productId,
        decimal averageRating,
        int reviewCount);

    [LoggerMessage(
        EventId = 6508,
        Level = LogLevel.Debug,
        Message = "Listed {Count} pending reviews (page={Page}).")]
    public static partial void PendingReviewsListed(ILogger logger, int count, int page);
}
