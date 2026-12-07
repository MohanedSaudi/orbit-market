using Orbit.Modules.Ordering.Domain.Checkout;

namespace Orbit.Modules.Ordering.Domain.Orders;

internal interface ISubOrderRepository
{
    Task<SubOrder?> GetByIdAsync(SubOrderId subOrderId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SubOrder>> GetByOrderGroupIdAsync(OrderGroupId orderGroupId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SubOrder>> GetByBuyerIdAsync(Guid buyerId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SubOrder>> GetUnshippedByStoreIdAsync(Guid storeId, CancellationToken cancellationToken);

    Task AddRangeAsync(IEnumerable<SubOrder> subOrders, CancellationToken cancellationToken);
}
