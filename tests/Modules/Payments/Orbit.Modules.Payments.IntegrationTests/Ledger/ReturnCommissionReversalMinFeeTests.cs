using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Contracts.Dtos;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Application.Ledger.ReverseEntry;

namespace Orbit.Modules.Payments.IntegrationTests.Ledger;

public sealed class ReturnCommissionReversalMinFeeTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Calculate_SingleLineReturnWithMinItemFee_ReversesExactMinFeeCommission()
    {
        // Line 1: qty=1, net=5_000, rate=5% (250) but MinItemFee=500 -> settled commission for Line 1 = 500.
        // Line 2: qty=1, net=20_000, rate=10% (2_000), MinItemFee=500 -> settled commission for Line 2 = 2_000.
        // Total settled commission = 2_500. Returning Line 1 (5_000) must reverse 500, not 250.
        SubOrderSummaryDto subOrder = BuildSubOrder(
            subtotalMinorUnits: 25_000,
            shippingFeeMinorUnits: 0,
            lines:
            [
                CreateLine(quantity: 1, netMinorUnits: 5_000, commissionRate: 0.05m, minItemFeeMinorUnits: 500),
                CreateLine(quantity: 1, netMinorUnits: 20_000, commissionRate: 0.10m, minItemFeeMinorUnits: 500),
            ]);

        Result<EscrowSettlementBreakdown> settled = EscrowSettlementCalculator.Calculate(subOrder, Currency.Egp);
        Assert.True(settled.IsSuccess);
        Assert.Equal(2_500, settled.Value.Commission.MinorUnits);

        Result<ReturnCommissionReversalBreakdown> reversal = ReturnCommissionReversalCalculator.Calculate(
            subOrder,
            Currency.Egp,
            refundMinorUnits: 5_000,
            settledCommissionMinorUnits: settled.Value.Commission.MinorUnits);

        Assert.True(reversal.IsSuccess);
        Assert.Equal(5_000, reversal.Value.RefundAmount.MinorUnits);
        Assert.Equal(500, reversal.Value.CommissionReversal.MinorUnits);
        Assert.Equal(4_500, reversal.Value.VendorDebit.MinorUnits);
    }

    [Fact]
    public void Calculate_MultiQuantitySingleLineReturnWithMinItemFee_ScalesMinFeeByQuantityAndCapsAtLineNet()
    {
        // Line 1: qty=3, net=6_000, rate=5% (300), MinItemFee=500 -> 500 * 3 = 1_500.
        // Line 2: qty=1, net=10_000, rate=10% (1_000), MinItemFee=500 -> 1_000.
        SubOrderSummaryDto subOrder = BuildSubOrder(
            subtotalMinorUnits: 16_000,
            shippingFeeMinorUnits: 0,
            lines:
            [
                CreateLine(quantity: 3, netMinorUnits: 6_000, commissionRate: 0.05m, minItemFeeMinorUnits: 500),
                CreateLine(quantity: 1, netMinorUnits: 10_000, commissionRate: 0.10m, minItemFeeMinorUnits: 500),
            ]);

        Result<ReturnCommissionReversalBreakdown> reversal = ReturnCommissionReversalCalculator.Calculate(
            subOrder,
            Currency.Egp,
            refundMinorUnits: 6_000);

        Assert.True(reversal.IsSuccess);
        Assert.Equal(1_500, reversal.Value.CommissionReversal.MinorUnits);
        Assert.Equal(4_500, reversal.Value.VendorDebit.MinorUnits);
    }

    private static OrderLineDto CreateLine(
        int quantity,
        long netMinorUnits,
        decimal commissionRate,
        long minItemFeeMinorUnits) =>
        new(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "SKU-MINFEE",
            quantity,
            IsCancelled: false,
            new OrderLinePriceSnapshotDto(
                netMinorUnits / quantity,
                netMinorUnits,
                0,
                netMinorUnits,
                0.14m,
                0,
                commissionRate,
                "EGP",
                BaseNow,
                MinItemCommissionFeeMinorUnits: minItemFeeMinorUnits));

    private static SubOrderSummaryDto BuildSubOrder(
        long subtotalMinorUnits,
        long shippingFeeMinorUnits,
        IReadOnlyList<OrderLineDto> lines) =>
        new(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "Completed",
            subtotalMinorUnits,
            shippingFeeMinorUnits,
            subtotalMinorUnits + shippingFeeMinorUnits,
            "EGP",
            new OrderAddressDto("Buyer", "+201001234567", "14 Maadi St", null, "Cairo", "EG-C", "11728", "EG"),
            BaseNow,
            BaseNow,
            lines);
}
