using Microsoft.EntityFrameworkCore;

using Npgsql;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Reviews.Persistence;

internal interface IReviewsRepository
{
    Task<DeliveredOrderLine?> GetDeliveredOrderLineAsync(Guid orderLineId, CancellationToken cancellationToken);

    Task UpsertDeliveredOrderLinesAsync(IReadOnlyList<DeliveredOrderLine> lines, CancellationToken cancellationToken);

    Task<bool> ExistsForOrderLineAsync(Guid orderLineId, CancellationToken cancellationToken);

    Task<Review?> GetByIdAsync(ReviewId reviewId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Review>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken);

    Task<IReadOnlyList<DeliveredOrderLine>> GetDeliveredLinesByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken);

    Task AddReviewAsync(Review review, CancellationToken cancellationToken);

    Task<Result> SaveChangesAsync(CancellationToken cancellationToken);
}

internal sealed class ReviewsRepository(ReviewsDbContext dbContext) : IReviewsRepository
{
    public Task<DeliveredOrderLine?> GetDeliveredOrderLineAsync(Guid orderLineId, CancellationToken cancellationToken)
        => dbContext.DeliveredOrderLines
            .FirstOrDefaultAsync(line => line.OrderLineId == orderLineId, cancellationToken);

    public async Task UpsertDeliveredOrderLinesAsync(
        IReadOnlyList<DeliveredOrderLine> lines,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0)
        {
            return;
        }

        Guid[] lineIds = [.. lines.Select(line => line.OrderLineId)];
        Dictionary<Guid, DeliveredOrderLine> existing = await dbContext.DeliveredOrderLines
            .Where(d => lineIds.Contains(d.OrderLineId))
            .ToDictionaryAsync(d => d.OrderLineId, cancellationToken)
            .ConfigureAwait(false);

        foreach (DeliveredOrderLine incoming in lines)
        {
            if (existing.TryGetValue(incoming.OrderLineId, out DeliveredOrderLine? current))
            {
                current.RefreshDelivery(incoming.ProductId, incoming.DeliveredAtUtc, incoming.RecordedAtUtc);
            }
            else
            {
                await dbContext.DeliveredOrderLines.AddAsync(incoming, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public Task<bool> ExistsForOrderLineAsync(Guid orderLineId, CancellationToken cancellationToken)
        => dbContext.Reviews.AnyAsync(review => review.OrderLineId == orderLineId, cancellationToken);

    public Task<Review?> GetByIdAsync(ReviewId reviewId, CancellationToken cancellationToken)
        => dbContext.Reviews.FirstOrDefaultAsync(review => review.Id == reviewId, cancellationToken);

    public async Task<IReadOnlyList<Review>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken)
        => await dbContext.Reviews
            .Where(review => review.BuyerId == buyerId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<DeliveredOrderLine>> GetDeliveredLinesByBuyerIdAsync(
        Guid buyerId,
        CancellationToken cancellationToken)
        => await dbContext.DeliveredOrderLines
            .Where(line => line.BuyerId == buyerId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task AddReviewAsync(Review review, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(review);
        await dbContext.Reviews.AddAsync(review, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Result.Success();
        }
        catch (DbUpdateException ex) when (IsUniqueOrderLineViolation(ex))
        {
            return ReviewErrors.DuplicateOrderLineReview;
        }
    }

    private static bool IsUniqueOrderLineViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException pg &&
        string.Equals(pg.SqlState, PostgresErrorCodes.UniqueViolation, StringComparison.Ordinal) &&
        string.Equals(pg.ConstraintName, "ix_reviews_order_line_id", StringComparison.Ordinal);
}
