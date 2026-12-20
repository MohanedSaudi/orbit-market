using FluentValidation.Results;

using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Reviews.ListPendingReviews;

namespace Orbit.Modules.Reviews.Tests;

public sealed class ListPendingReviewsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Validator_RejectsInvalidPageAndPageSize()
    {
        ListPendingReviewsValidator validator = new();

        ValidationResult badPage = validator.Validate(new ListPendingReviewsRequest(Page: 0, PageSize: 20));
        ValidationResult badSizeLow = validator.Validate(new ListPendingReviewsRequest(Page: 1, PageSize: 0));
        ValidationResult badSizeHigh = validator.Validate(new ListPendingReviewsRequest(Page: 1, PageSize: 101));
        ValidationResult valid = validator.Validate(new ListPendingReviewsRequest(Page: 1, PageSize: 20));

        Assert.False(badPage.IsValid);
        Assert.False(badSizeLow.IsValid);
        Assert.False(badSizeHigh.IsValid);
        Assert.True(valid.IsValid);
    }

    [Fact]
    public async Task Handler_ReturnsPendingReviewsFromReader()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        PendingReviewItemResponse item = new(
            Guid.CreateVersion7(Now),
            Guid.CreateVersion7(Now),
            "Mona",
            5,
            "Great",
            "Works well",
            Now);

        FakePendingReviewsReader reader = new(new ListPendingReviewsResponse(1, 20, 1, [item]));
        ListPendingReviewsHandler handler = new(reader, NullLogger<ListPendingReviewsHandler>.Instance);

        Result<ListPendingReviewsResponse> result = await handler.HandleAsync(
            new ListPendingReviewsRequest(1, 20),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value.TotalCount);
        Assert.Single(result.Value.Items);
        Assert.Equal(item.ReviewId, result.Value.Items[0].ReviewId);
    }

    private sealed class FakePendingReviewsReader(ListPendingReviewsResponse response) : IPendingReviewsReader
    {
        public Task<ListPendingReviewsResponse> GetPendingAsync(
            int page,
            int pageSize,
            CancellationToken cancellationToken)
            => Task.FromResult(response);
    }
}
