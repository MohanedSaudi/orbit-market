using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.Dtos;

namespace Orbit.Modules.Payments.Application.Ledger;

internal sealed record EscrowSettlementBreakdown(
    Money NetGoods,
    Money Commission,
    Money VendorNet,
    Money TotalEscrow);

/// <summary>
/// Computes exact minor-unit commission on active net goods excluding shipping using banker's rounding
/// (MidpointRounding.ToEven) and guarantees exact conservation: Commission + VendorNet == TotalEscrow.
/// </summary>
internal static class EscrowSettlementCalculator
{
    public static Result<EscrowSettlementBreakdown> Calculate(
        SubOrderSummaryDto subOrder,
        Currency currency)
    {
        ArgumentNullException.ThrowIfNull(subOrder);
        ArgumentNullException.ThrowIfNull(currency);

        if (subOrder.TotalMinorUnits <= 0 || subOrder.SubtotalMinorUnits < 0 || subOrder.ShippingFeeMinorUnits < 0)
        {
            return Error.Validation("Ledger.InvalidSubOrderAmounts", "Sub-order amounts must be non-negative with a positive total.");
        }

        if (subOrder.SubtotalMinorUnits + subOrder.ShippingFeeMinorUnits != subOrder.TotalMinorUnits)
        {
            return Error.Validation("Ledger.SubOrderTotalMismatch", "Sub-order subtotal plus shipping fee must equal total.");
        }

        List<OrderLineDto> activeLines = [.. subOrder.Lines.Where(l => !l.IsCancelled)];
        if (subOrder.SubtotalMinorUnits > 0 && activeLines.Count == 0)
        {
            return Error.Validation("Ledger.MissingOrderLines", "Active order lines are required to compute frozen commission.");
        }

        long netGoodsMinorUnits = 0;
        decimal exactCommissionMinorUnits = 0m;

        foreach (OrderLineDto line in activeLines)
        {
            OrderLinePriceSnapshotDto snap = line.PriceSnapshot;
            if (!string.Equals(snap.CurrencyCode, currency.Code, StringComparison.OrdinalIgnoreCase))
            {
                return Error.Validation("Ledger.LineCurrencyMismatch", $"Order line currency '{snap.CurrencyCode}' does not match '{currency.Code}'.");
            }

            if (snap.NetAmountMinorUnits < 0)
            {
                return Error.Validation("Ledger.InvalidLineNetAmount", "Order line net amount cannot be negative.");
            }

            if (snap.CommissionRate < 0m || snap.CommissionRate > 1m)
            {
                return Error.Validation("Ledger.InvalidCommissionRate", $"Order line commission rate '{snap.CommissionRate}' is out of range [0, 1].");
            }

            netGoodsMinorUnits += snap.NetAmountMinorUnits;
            exactCommissionMinorUnits += snap.NetAmountMinorUnits * snap.CommissionRate;
        }

        if (netGoodsMinorUnits != subOrder.SubtotalMinorUnits)
        {
            return Error.Validation("Ledger.SubtotalLinesMismatch", "Sum of active order line net amounts must equal sub-order subtotal.");
        }

        long commissionMinorUnits = Math.Clamp(Money.RoundBankers(exactCommissionMinorUnits), 0L, netGoodsMinorUnits);
        long vendorNetMinorUnits = subOrder.TotalMinorUnits - commissionMinorUnits;

        return Result.Success(new EscrowSettlementBreakdown(
            Money.FromMinorUnits(netGoodsMinorUnits, currency).Value,
            Money.FromMinorUnits(commissionMinorUnits, currency).Value,
            Money.FromMinorUnits(vendorNetMinorUnits, currency).Value,
            Money.FromMinorUnits(subOrder.TotalMinorUnits, currency).Value));
    }
}
