using Microsoft.EntityFrameworkCore;

using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;
using Orbit.Modules.Ordering.Infrastructure.Persistence;

namespace Orbit.Modules.Ordering.Infrastructure.Returns;

internal sealed class ReturnRequestRepository(OrderingDbContext dbContext) : IReturnRequestRepository
{
    public Task<ReturnRequest?> GetByIdAsync(ReturnRequestId returnRequestId, CancellationToken cancellationToken) =>
        dbContext.ReturnRequests
            .FirstOrDefaultAsync(x => x.Id == returnRequestId, cancellationToken);

    public Task<ReturnRequest?> GetActiveBySubOrderIdAsync(SubOrderId subOrderId, CancellationToken cancellationToken) =>
        dbContext.ReturnRequests
            .FirstOrDefaultAsync(
                x => x.SubOrderId == subOrderId && x.Status != ReturnStatus.Rejected,
                cancellationToken);

    public async Task AddAsync(ReturnRequest returnRequest, CancellationToken cancellationToken) =>
        await dbContext.ReturnRequests.AddAsync(returnRequest, cancellationToken).ConfigureAwait(false);
}
