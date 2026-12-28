using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Ordering.Domain.Orders;

namespace Orbit.Modules.Ordering.Application.PublicApi;

internal sealed class OrderingApi(ISubOrderRepository subOrderRepository) : IOrderingApi
{
    public async Task<SubOrderSummaryDto?> GetSubOrderSummaryAsync(
        Guid subOrderId,
        CancellationToken cancellationToken)
    {
        if (subOrderId == Guid.Empty)
        {
            return null;
        }

        SubOrder? subOrder = await subOrderRepository
            .GetByIdAsync(SubOrderId.From(subOrderId), cancellationToken)
            .ConfigureAwait(false);

        if (subOrder is null)
        {
            return null;
        }

        return new SubOrderSummaryDto(
            subOrder.Id.Value,
            subOrder.OrderGroupId.Value,
            subOrder.BuyerId,
            subOrder.StoreId,
            subOrder.Status.ToString(),
            subOrder.Subtotal.MinorUnits,
            subOrder.ShippingFee.MinorUnits,
            subOrder.Total.MinorUnits,
            subOrder.Currency.Code,
            new OrderAddressDto(
                subOrder.ShippingAddress.RecipientName,
                subOrder.ShippingAddress.Phone,
                subOrder.ShippingAddress.Line1,
                subOrder.ShippingAddress.Line2,
                subOrder.ShippingAddress.City,
                subOrder.ShippingAddress.GovernorateCode,
                subOrder.ShippingAddress.PostalCode,
                subOrder.ShippingAddress.CountryCode),
            subOrder.PlacedAt,
            subOrder.ReturnWindowClosesAt,
            [
                .. subOrder.Lines.Select(line => new OrderLineDto(
                    line.Id.Value,
                    line.SkuId,
                    line.SkuCode,
                    line.Quantity.Value,
                    line.IsCancelled,
                    new OrderLinePriceSnapshotDto(
                        line.PriceSnapshot.UnitPrice.MinorUnits,
                        line.PriceSnapshot.GrossAmount.MinorUnits,
                        line.PriceSnapshot.DiscountAmount.MinorUnits,
                        line.PriceSnapshot.NetAmount.MinorUnits,
                        line.PriceSnapshot.TaxRate,
                        line.PriceSnapshot.TaxAmount.MinorUnits,
                        line.PriceSnapshot.CommissionRate,
                        line.PriceSnapshot.Currency.Code,
                        line.PriceSnapshot.PricedAt,
                        line.PriceSnapshot.MinItemCommissionFeeMinorUnits))),
            ]);
    }

    public async Task<bool> HasBuyerDeliveredSkuAsync(
        Guid buyerId,
        Guid skuId,
        CancellationToken cancellationToken)
    {
        if (buyerId == Guid.Empty || skuId == Guid.Empty)
        {
            return false;
        }

        IReadOnlyList<SubOrder> subOrders = await subOrderRepository
            .GetByBuyerIdAsync(buyerId, cancellationToken)
            .ConfigureAwait(false);

        return subOrders.Any(so =>
            so.Status is SubOrderStatus.Delivered or SubOrderStatus.Completed
            && so.Lines.Any(line => line.SkuId == skuId && !line.IsCancelled));
    }
}
