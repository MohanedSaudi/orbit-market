# Module: Reviews

- Subdomain type: **generic**
- Style: Vertical slice, one folder per use case
- Schema: `reviews`
- Note: vertical slice
- Public API: `IReviewsApi` in `Orbit.Modules.Reviews.Contracts`

## Use-case slices

CreateReview, ModerateReview, ListProductReviews, GetRatingSummary, DeleteMyReview

## Integration events published

| Event | Raised when | Who reacts |
|---|---|---|
| `ReviewSubmitted` | Verified buyer posts | Notifications: alert moderators |
| `ReviewPublished` | Moderator approves | Catalog: update rating copy<br>Vendors: update score<br>Reporting: reviews |
| `ReviewRejected` | Moderator rejects | Notifications: tell author |

## Integration events consumed

- `ShipmentDelivered` (from Fulfillment)
- `UserAnonymized` (from Identity)

## User stories

- **US-REV-01** [R2] As a buyer of a delivered item, I want to leave a review, so that others benefit.
  - Given a delivered line, when I submit a review, then it is held for moderation and counts once per order line

## Expected files

```
Reviews/  # vertical slice
  Orbit.Modules.Reviews.Contracts/
    IReviewsApi.cs
    IntegrationEvents/
      ReviewSubmittedIntegrationEvent.cs
      ReviewPublishedIntegrationEvent.cs
      ReviewRejectedIntegrationEvent.cs
  Orbit.Modules.Reviews/  # one folder per use case
    CreateReview/
      CreateReviewEndpoint.cs
      CreateReviewRequest.cs
      CreateReviewHandler.cs
      CreateReviewValidator.cs
      CreateReviewResponse.cs
    ModerateReview/
      ModerateReviewEndpoint.cs
      ModerateReviewRequest.cs
      ModerateReviewHandler.cs
      ModerateReviewValidator.cs
      ModerateReviewResponse.cs
    ListProductReviews/
      ListProductReviewsEndpoint.cs
      ListProductReviewsRequest.cs
      ListProductReviewsHandler.cs
      ListProductReviewsValidator.cs
      ListProductReviewsResponse.cs
    GetRatingSummary/
      GetRatingSummaryEndpoint.cs
      GetRatingSummaryRequest.cs
      GetRatingSummaryHandler.cs
      GetRatingSummaryValidator.cs
      GetRatingSummaryResponse.cs
    DeleteMyReview/
      DeleteMyReviewEndpoint.cs
      DeleteMyReviewRequest.cs
      DeleteMyReviewHandler.cs
      DeleteMyReviewValidator.cs
      DeleteMyReviewResponse.cs
    Review.cs
    ReviewStatus.cs
    Consumers/
      OnShipmentDeliveredHandler.cs
      OnUserAnonymizedHandler.cs
    Persistence/
      ReviewsDbContext.cs
      Migrations/
        0001_Initial.cs
    ReviewsModule.cs
    ReviewsEndpoints.cs
```
