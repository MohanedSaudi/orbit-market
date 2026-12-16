using FluentValidation.Results;

using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Contracts;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Reviews.Consumers;
using Orbit.Modules.Reviews.Contracts.Dtos;
using Orbit.Modules.Reviews.CreateReview;
using Orbit.Modules.Reviews.DeleteMyReview;
using Orbit.Modules.Reviews.GetRatingSummary;
using Orbit.Modules.Reviews.ListProductReviews;
using Orbit.Modules.Reviews.ModerateReview;
using Orbit.Modules.Reviews.Persistence;

namespace Orbit.Modules.Reviews.Tests;

public sealed class ReviewsSlicesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 11, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OnShipmentDelivered_MaterializesDeliveredNonCancelledLines_UsingOrderingAndCatalog()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(Now);
        FakeReviewsRepository repository = new();

        Guid subOrderId = Guid.CreateVersion7(Now);
        Guid buyerId = Guid.CreateVersion7(Now);
        Guid storeId = Guid.CreateVersion7(Now);
        Guid sku1 = Guid.CreateVersion7(Now);
        Guid sku2Cancelled = Guid.CreateVersion7(Now);
        Guid product1 = Guid.CreateVersion7(Now);
        Guid line1 = Guid.CreateVersion7(Now);
        Guid line2Cancelled = Guid.CreateVersion7(Now);

        FakeOrderingApi orderingApi = new(new SubOrderSummaryDto(
            subOrderId,
            Guid.CreateVersion7(Now),
            buyerId,
            storeId,
            "Delivered",
            1000,
            100,
            1100,
            "EGP",
            new OrderAddressDto("Buyer", "+201000000000", "1 St", null, "Cairo", "C", null, "EG"),
            Now.AddDays(-2),
            Now.AddDays(12),
            [
                new OrderLineDto(line1, sku1, "SKU-1", 1, false, new OrderLinePriceSnapshotDto(1000, 1000, 0, 1000, 0.14m, 140, 0.1m, "EGP", Now)),
                new OrderLineDto(line2Cancelled, sku2Cancelled, "SKU-2", 1, true, new OrderLinePriceSnapshotDto(500, 500, 0, 500, 0.14m, 70, 0.1m, "EGP", Now)),
            ]));

        FakeCatalogApi catalogApi = new(
            [
                new VariantSummaryDto(
                    sku1,
                    product1,
                    storeId,
                    "SKU-1",
                    new LocalizedTextDto("Widget", "أداة"),
                    new Dictionary<string, string>(),
                    true),
            ]);

        OnShipmentDeliveredHandler handler = new(
            repository,
            orderingApi,
            clock,
            NullLogger<OnShipmentDeliveredHandler>.Instance,
            catalogApi);

        ShipmentDeliveredIntegrationEvent evt = new(
            Guid.CreateVersion7(Now),
            Now,
            Guid.CreateVersion7(Now),
            subOrderId,
            "ARAMEX",
            "TRK-1",
            Now);

        await handler.HandleAsync(
            new ConsumeContext<ShipmentDeliveredIntegrationEvent>(
                evt,
                evt.EventId,
                FulfillmentEventTypes.ShipmentDelivered,
                1,
                evt.OccurredAt,
                evt.SubOrderId.ToString("D"),
                1,
                null,
                null,
                null,
                1,
                0),
            ct);

        DeliveredOrderLine? storedLine1 = await repository.GetDeliveredOrderLineAsync(line1, ct);
        DeliveredOrderLine? storedLine2 = await repository.GetDeliveredOrderLineAsync(line2Cancelled, ct);

        Assert.NotNull(storedLine1);
        Assert.Equal(buyerId, storedLine1.BuyerId);
        Assert.Equal(product1, storedLine1.ProductId);
        Assert.Equal(sku1, storedLine1.VariantId);
        Assert.Equal(storeId, storedLine1.StoreId);
        Assert.Null(storedLine2);
    }

    [Fact]
    public async Task CreateReview_VerifiedDeliveredLine_EntersPending_AndRejectsSecondReviewWithConflict409()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(Now);
        FakeReviewsRepository repository = new();

        Guid buyerId = Guid.CreateVersion7(Now);
        Guid otherBuyerId = Guid.CreateVersion7(Now);
        Guid orderLineId = Guid.CreateVersion7(Now);
        Guid undeliveredLineId = Guid.CreateVersion7(Now);
        Guid productId = Guid.CreateVersion7(Now);
        Guid variantId = Guid.CreateVersion7(Now);
        Guid storeId = Guid.CreateVersion7(Now);

        await repository.UpsertDeliveredOrderLinesAsync(
            [
                DeliveredOrderLine.Create(orderLineId, Guid.CreateVersion7(Now), buyerId, productId, variantId, storeId, Now.AddHours(-1), Now),
            ],
            ct);

        CreateReviewHandler handler = new(repository, clock, NullLogger<CreateReviewHandler>.Instance);

        Result<CreateReviewResponse> undelivered = await handler.HandleAsync(
            new CreateReviewRequest(buyerId, undeliveredLineId, 5, "Title", "Great!"),
            ct);
        Assert.True(undelivered.IsFailure);
        Assert.Equal(ErrorType.Validation, undelivered.Error.Type);

        Result<CreateReviewResponse> wrongBuyer = await handler.HandleAsync(
            new CreateReviewRequest(otherBuyerId, orderLineId, 5, "Title", "Great!"),
            ct);
        Assert.True(wrongBuyer.IsFailure);
        Assert.Equal(ErrorType.Forbidden, wrongBuyer.Error.Type);

        Result<CreateReviewResponse> created = await handler.HandleAsync(
            new CreateReviewRequest(buyerId, orderLineId, 5, "Nice", "Works great", "Ahmed"),
            ct);
        Assert.True(created.IsSuccess);
        Assert.Equal(ReviewStatus.Pending, created.Value.Status);

        Result<CreateReviewResponse> duplicate = await handler.HandleAsync(
            new CreateReviewRequest(buyerId, orderLineId, 4, "Again", "Second attempt"),
            ct);
        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorType.Conflict, duplicate.Error.Type);
    }

    [Fact]
    public async Task ModerateReview_And_DeleteMyReview_And_UserAnonymized_EnforceRules()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider clock = new(Now);
        FakeReviewsRepository repository = new();

        Guid buyerId = Guid.CreateVersion7(Now);
        Guid moderatorId = Guid.CreateVersion7(Now);
        Guid orderLineId = Guid.CreateVersion7(Now);
        Guid productId = Guid.CreateVersion7(Now);

        await repository.UpsertDeliveredOrderLinesAsync(
            [
                DeliveredOrderLine.Create(orderLineId, Guid.CreateVersion7(Now), buyerId, productId, Guid.CreateVersion7(Now), Guid.CreateVersion7(Now), Now.AddHours(-2), Now),
            ],
            ct);

        CreateReviewHandler createHandler = new(repository, clock, NullLogger<CreateReviewHandler>.Instance);
        Result<CreateReviewResponse> created = await createHandler.HandleAsync(
            new CreateReviewRequest(buyerId, orderLineId, 5, "Excellent", "Fast shipping.", "Nadia"),
            ct);
        Assert.True(created.IsSuccess);

        ModerateReviewHandler moderateHandler = new(repository, clock, NullLogger<ModerateReviewHandler>.Instance);
        Result<ModerateReviewResponse> approved = await moderateHandler.HandleAsync(
            new ModerateReviewRequest(created.Value.ReviewId, moderatorId, Approve: true, Reason: null),
            ct);
        Assert.True(approved.IsSuccess);
        Assert.Equal(ReviewStatus.Approved, approved.Value.Status);

        OnUserAnonymizedHandler anonymizeHandler = new(repository, clock, NullLogger<OnUserAnonymizedHandler>.Instance);
        UserAnonymizedIntegrationEvent anonEvent = new(Guid.CreateVersion7(Now), Now, buyerId);
        await anonymizeHandler.HandleAsync(
            new ConsumeContext<UserAnonymizedIntegrationEvent>(
                anonEvent,
                anonEvent.EventId,
                "identity.user-anonymized",
                1,
                anonEvent.OccurredAt,
                buyerId.ToString("D"),
                1,
                null,
                null,
                null,
                1,
                0),
            ct);

        Review? stored = await repository.GetByIdAsync(ReviewId.From(created.Value.ReviewId), ct);
        Assert.NotNull(stored);
        Assert.Null(stored.BuyerId);
        Assert.True(stored.IsAnonymized);
        Assert.Equal("Deleted User", stored.AuthorDisplayName);

        DeleteMyReviewHandler deleteHandler = new(repository, clock, NullLogger<DeleteMyReviewHandler>.Instance);
        Result<DeleteMyReviewResponse> deleteAfterAnon = await deleteHandler.HandleAsync(
            new DeleteMyReviewRequest(created.Value.ReviewId, buyerId),
            ct);
        Assert.True(deleteAfterAnon.IsFailure);
        Assert.Equal(ErrorType.Forbidden, deleteAfterAnon.Error.Type);
    }

    [Fact]
    public async Task ListProductReviews_And_GetRatingSummary_And_Validators_BehaveAsExpected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid productId = Guid.CreateVersion7(Now);
        Guid reviewId = Guid.CreateVersion7(Now);

        FakeProductReviewsReader listReader = new(
            [new ProductReviewItemResponse(reviewId, productId, "Deleted User", true, 5, "Great", "Loved it", Now)]);
        ListProductReviewsHandler listHandler = new(listReader, NullLogger<ListProductReviewsHandler>.Instance);

        Result<ListProductReviewsResponse> listed = await listHandler.HandleAsync(
            new ListProductReviewsRequest(productId, Page: 1, PageSize: 20),
            ct);
        Assert.True(listed.IsSuccess);
        Assert.Single(listed.Value.Items);
        Assert.True(listed.Value.Items[0].IsAnonymized);

        FakeRatingSummaryReader summaryReader = new(
            new ProductRatingSummaryDto(productId, 4.50m, 2, 0, 0, 0, 1, 1));
        GetRatingSummaryHandler summaryHandler = new(summaryReader, NullLogger<GetRatingSummaryHandler>.Instance);

        Result<GetRatingSummaryResponse> summary = await summaryHandler.HandleAsync(
            new GetRatingSummaryRequest(productId),
            ct);
        Assert.True(summary.IsSuccess);
        Assert.Equal(4.50m, summary.Value.AverageRating);
        Assert.Equal(2, summary.Value.ReviewCount);

        CreateReviewValidator createValidator = new();
        ValidationResult invalidCreate = await createValidator.ValidateAsync(
            new CreateReviewRequest(Guid.Empty, Guid.Empty, 6, new string('a', 121), ""),
            ct);
        Assert.False(invalidCreate.IsValid);

        ModerateReviewValidator moderateValidator = new();
        ValidationResult invalidModerate = await moderateValidator.ValidateAsync(
            new ModerateReviewRequest(reviewId, Guid.CreateVersion7(Now), Approve: false, Reason: ""),
            ct);
        Assert.False(invalidModerate.IsValid);
    }

    private sealed class FakeReviewsRepository : IReviewsRepository
    {
        private readonly Dictionary<Guid, DeliveredOrderLine> _deliveredLines = [];
        private readonly Dictionary<Guid, Review> _reviews = [];

        public Task<DeliveredOrderLine?> GetDeliveredOrderLineAsync(Guid orderLineId, CancellationToken cancellationToken)
            => Task.FromResult(_deliveredLines.GetValueOrDefault(orderLineId));

        public Task UpsertDeliveredOrderLinesAsync(IReadOnlyList<DeliveredOrderLine> lines, CancellationToken cancellationToken)
        {
            foreach (DeliveredOrderLine line in lines)
            {
                _deliveredLines[line.OrderLineId] = line;
            }

            return Task.CompletedTask;
        }

        public Task<bool> ExistsForOrderLineAsync(Guid orderLineId, CancellationToken cancellationToken)
            => Task.FromResult(_reviews.Values.Any(r => r.OrderLineId == orderLineId));

        public Task<Review?> GetByIdAsync(ReviewId reviewId, CancellationToken cancellationToken)
            => Task.FromResult(_reviews.GetValueOrDefault(reviewId.Value));

        public Task<IReadOnlyList<Review>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Review>>([.. _reviews.Values.Where(r => r.BuyerId == buyerId)]);

        public Task<IReadOnlyList<DeliveredOrderLine>> GetDeliveredLinesByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<DeliveredOrderLine>>([.. _deliveredLines.Values.Where(l => l.BuyerId == buyerId)]);

        public Task AddReviewAsync(Review review, CancellationToken cancellationToken)
        {
            _reviews[review.Id.Value] = review;
            return Task.CompletedTask;
        }

        public Task<Result> SaveChangesAsync(CancellationToken cancellationToken)
        {
            bool duplicate = _reviews.Values.GroupBy(r => r.OrderLineId).Any(g => g.Count() > 1);
            return Task.FromResult(duplicate
                ? Result.Failure(ReviewErrors.DuplicateOrderLineReview)
                : Result.Success());
        }
    }

    private sealed class FakeOrderingApi(SubOrderSummaryDto? subOrder) : IOrderingApi
    {
        public Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(Guid subOrderId, CancellationToken cancellationToken)
            => Task.FromResult(subOrder is not null && subOrder.SubOrderId == subOrderId ? subOrder : null);

        public Task<bool> HasBuyerDeliveredSkuAsync(Guid buyerId, Guid skuId, CancellationToken cancellationToken)
            => Task.FromResult(false);
    }

    private sealed class FakeCatalogApi(IReadOnlyList<VariantSummaryDto> variants) : ICatalogApi
    {
        public Task<ProductSummaryDto?> GetProductAsync(Guid productId, CancellationToken cancellationToken)
            => Task.FromResult<ProductSummaryDto?>(null);

        public Task<VariantSummaryDto?> GetVariantAsync(Guid variantId, CancellationToken cancellationToken)
            => Task.FromResult(variants.FirstOrDefault(v => v.VariantId == variantId));

        public Task<IReadOnlyList<VariantSummaryDto>> GetVariantsByIdsAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<VariantSummaryDto>>([.. variants.Where(v => variantIds.Contains(v.VariantId))]);

        public Task<CategoryDto?> GetCategoryAsync(Guid categoryId, CancellationToken cancellationToken)
            => Task.FromResult<CategoryDto?>(null);
    }

    private sealed class FakeProductReviewsReader(IReadOnlyList<ProductReviewItemResponse> items) : IProductReviewsReader
    {
        public Task<ListProductReviewsResponse> GetApprovedAsync(Guid productId, int page, int pageSize, CancellationToken cancellationToken)
            => Task.FromResult(new ListProductReviewsResponse(productId, page, pageSize, items.Count, items));
    }

    private sealed class FakeRatingSummaryReader(ProductRatingSummaryDto summary) : IRatingSummaryReader
    {
        public Task<ProductRatingSummaryDto> GetSummaryAsync(Guid productId, CancellationToken cancellationToken)
            => Task.FromResult(summary with { ProductId = productId });
    }
}
