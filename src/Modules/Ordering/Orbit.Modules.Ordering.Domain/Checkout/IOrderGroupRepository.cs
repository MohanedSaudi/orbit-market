namespace Orbit.Modules.Ordering.Domain.Checkout;

internal interface IOrderGroupRepository
{
    Task<OrderGroup?> GetByIdAsync(OrderGroupId orderGroupId, CancellationToken cancellationToken);

    Task<OrderGroup?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);

    Task AddAsync(OrderGroup orderGroup, CancellationToken cancellationToken);
}
