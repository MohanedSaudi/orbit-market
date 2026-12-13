using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Domain.Returns;

internal interface IReturnRequestRepository
{
    Task<ReturnRequest?> GetByIdAsync(ReturnRequestId returnRequestId, CancellationToken cancellationToken);

    Task<ReturnRequest?> GetActiveBySubOrderIdAsync(SubOrderId subOrderId, CancellationToken cancellationToken);

    Task AddAsync(ReturnRequest returnRequest, CancellationToken cancellationToken);
}
