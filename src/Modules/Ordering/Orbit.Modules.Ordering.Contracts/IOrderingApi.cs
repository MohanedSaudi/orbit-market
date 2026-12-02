using Orbit.Modules.Ordering.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Contracts;

public interface IOrderingApi
{
    Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(
        Guid subOrderId,
        CancellationToken cancellationToken);

    Task<bool> HasBuyerDeliveredSkuAsync(
        Guid buyerId,
        Guid skuId,
        CancellationToken cancellationToken);
}
