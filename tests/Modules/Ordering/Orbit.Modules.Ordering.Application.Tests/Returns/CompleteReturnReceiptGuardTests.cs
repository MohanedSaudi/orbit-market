using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Contracts;
using Orbit.Modules.Fulfillment.Contracts.Dtos;
using Orbit.Modules.Ordering.Application.Returns;
using Orbit.Modules.Ordering.Application.Returns.CompleteReturn;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;

namespace Orbit.Modules.Ordering.Application.Tests.Returns;

public sealed class CompleteReturnReceiptGuardTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CompleteReturn_BeforeReturnReceived_ReturnsConflictWithoutCompleting()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (FakeTimeProvider clock, FakeSubOrderRepository subOrders, FakeReturnRequestRepository returns, FakeVendorsStoreGateway vendors, ReturnRequest rr, SubOrder subOrder, Guid vendorMemberId)
            = SeedApprovedReturn();

        StubFulfillmentApi fulfillmentApi = new(returnStatus: "ReturnInTransit");
        CompleteReturnCommandHandler handler = new(
            returns,
            subOrders,
            vendors,
            fulfillmentApi,
            clock,
            NullLogger<CompleteReturnCommandHandler>.Instance);

        Result<ReturnRequestResponse> result = await handler.HandleAsync(
            new CompleteReturnCommand(rr.Id.Value, vendorMemberId, IsAdmin: false, "Premature attempt"),
            ct);

        Assert.True(result.IsFailure);
        Assert.Equal(ReturnUseCaseErrors.ReturnNotReceived.Code, result.Error.Code);
        Assert.Equal(ErrorType.Conflict, result.Error.Type);
        Assert.Equal(ReturnStatus.Approved, rr.Status);
        Assert.Equal(SubOrderStatus.ReturnRequested, subOrder.Status);
    }

    [Fact]
    public async Task CompleteReturn_AfterReturnReceived_SucceedsWithServerComputedRefundAmount()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (FakeTimeProvider clock, FakeSubOrderRepository subOrders, FakeReturnRequestRepository returns, FakeVendorsStoreGateway vendors, ReturnRequest rr, SubOrder subOrder, Guid vendorMemberId)
            = SeedApprovedReturn();

        StubFulfillmentApi fulfillmentApi = new(returnStatus: "ReturnReceived");
        CompleteReturnCommandHandler handler = new(
            returns,
            subOrders,
            vendors,
            fulfillmentApi,
            clock,
            NullLogger<CompleteReturnCommandHandler>.Instance);

        Result<ReturnRequestResponse> result = await handler.HandleAsync(
            new CompleteReturnCommand(rr.Id.Value, vendorMemberId, IsAdmin: false, "Inspected"),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("Completed", result.Value.Status);
        Assert.Equal(subOrder.Total.MinorUnits, result.Value.RefundMinorUnits);
        Assert.Equal(SubOrderStatus.Returned, subOrder.Status);
    }

    private static (FakeTimeProvider, FakeSubOrderRepository, FakeReturnRequestRepository, FakeVendorsStoreGateway, ReturnRequest, SubOrder, Guid) SeedApprovedReturn()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeSubOrderRepository subOrders = new();
        FakeReturnRequestRepository returns = new();
        FakeVendorsStoreGateway vendors = new();
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorMemberId = Guid.CreateVersion7();
        vendors.AddMember(storeId, vendorMemberId);

        SubOrder subOrder = OrderOperationsHandlerTests.CreatePlacedSubOrder(buyerId, storeId, clock, "SKU-GUARD-1");
        Assert.True(subOrder.Confirm(clock).IsSuccess);
        Assert.True(subOrder.Pack(clock).IsSuccess);
        Assert.True(subOrder.MarkShipped(Guid.CreateVersion7(), clock).IsSuccess);
        Assert.True(subOrder.MarkDelivered(clock).IsSuccess);
        Assert.True(subOrder.RequestReturn(clock).IsSuccess);
        subOrders.Items.Add(subOrder);

        ReturnRequest rr = ReturnRequest.Create(
            subOrder.Id,
            subOrder.OrderGroupId,
            buyerId,
            storeId,
            ReturnReason.Defective,
            "Broken",
            null,
            subOrder.Total,
            clock).Value;
        Assert.True(rr.Approve(vendorMemberId, clock).IsSuccess);
        returns.Items.Add(rr);

        return (clock, subOrders, returns, vendors, rr, subOrder, vendorMemberId);
    }

    private sealed class StubFulfillmentApi(string? returnStatus) : IFulfillmentApi
    {
        public Task<ShipmentDto?> GetShipmentBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken)
            => Task.FromResult<ShipmentDto?>(null);

        public Task<ShipmentDto?> GetReturnShipmentBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken)
            => Task.FromResult(returnStatus is null
                ? null
                : new ShipmentDto(
                    Guid.CreateVersion7(),
                    subOrderId,
                    Guid.CreateVersion7(),
                    "Return",
                    returnStatus,
                    "BOSTA",
                    "RET-123",
                    BaseTime,
                    null,
                    []));

        public Task<PendingShipmentDto?> GetPendingShipmentBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken)
            => Task.FromResult<PendingShipmentDto?>(null);
    }
}
