using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;
using Orbit.Modules.Ordering.Domain.Returns.Events;

namespace Orbit.Modules.Ordering.Domain.Tests;

public sealed class ReturnRequestAggregateTests
{
    private readonly FakeTimeProvider _clock = new();

    [Fact]
    public void HappyPath_RequestedApprovedCompleted_RaisesEachEventOnceAndEnforcesSingleReturnCompleted()
    {
        SubOrderId subOrderId = SubOrderId.New(_clock);
        OrderGroupId orderGroupId = OrderGroupId.New(_clock);
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid vendorMemberId = Guid.CreateVersion7();
        Money maxRefund = Money.FromMinorUnits(25_000, Currency.Egp).Value;

        Result<ReturnRequest> created = ReturnRequest.Create(
            subOrderId,
            orderGroupId,
            buyerId,
            storeId,
            ReturnReason.Defective,
            "  Screen flickers after 10 minutes  ",
            ["https://cdn.orbit.test/returns/photo-1.jpg"],
            maxRefund,
            _clock);

        Assert.True(created.IsSuccess);
        ReturnRequest request = created.Value;
        Assert.Equal(ReturnStatus.Requested, request.Status);
        Assert.Equal(ReturnReason.Defective, request.Reason);
        Assert.Equal("Screen flickers after 10 minutes", request.Details);
        Assert.Equal(["https://cdn.orbit.test/returns/photo-1.jpg"], request.PhotoUrls);
        Assert.Equal(maxRefund, request.MaxRefundableAmount);
        Assert.Null(request.RefundAmount);
        Assert.Single(request.DomainEvents, e => e is ReturnRequestedDomainEvent);

        request.ClearDomainEvents();
        _clock.Advance(TimeSpan.FromHours(2));

        Result approved = request.Approve(vendorMemberId, _clock);
        Assert.True(approved.IsSuccess);
        Assert.Equal(ReturnStatus.Approved, request.Status);
        Assert.Equal(vendorMemberId, request.ApprovedByUserId);
        Assert.NotNull(request.ApprovedAt);
        Assert.Single(request.DomainEvents, e => e is ReturnApprovedDomainEvent);

        request.ClearDomainEvents();
        _clock.Advance(TimeSpan.FromDays(2));

        Money partialRefund = Money.FromMinorUnits(20_000, Currency.Egp).Value;
        Result completed = request.Complete(vendorMemberId, partialRefund, "  Verified defect  ", _clock);
        Assert.True(completed.IsSuccess);
        Assert.Equal(ReturnStatus.Completed, request.Status);
        Assert.Equal(partialRefund, request.RefundAmount);
        Assert.Equal("Verified defect", request.ResolutionNote);
        Assert.Equal(vendorMemberId, request.CompletedByUserId);
        Assert.NotNull(request.CompletedAt);
        ReturnCompletedDomainEvent completedEvent = Assert.Single(request.DomainEvents.OfType<ReturnCompletedDomainEvent>());
        Assert.Equal(partialRefund, completedEvent.RefundAmount);
        Assert.Equal(ReturnReason.Defective, completedEvent.Reason);

        // Single ReturnCompleted trigger: second Complete must fail and raise zero events
        request.ClearDomainEvents();
        Result duplicateComplete = request.Complete(vendorMemberId, partialRefund, "Retry", _clock);
        Assert.True(duplicateComplete.IsFailure);
        Assert.Equal(ReturnErrors.AlreadyCompleted, duplicateComplete.Error);
        Assert.Equal(ErrorType.Conflict, duplicateComplete.Error.Type);
        Assert.Empty(request.DomainEvents);
    }

    [Fact]
    public void Reject_FromRequested_TransitionsToTerminalRejectedAndBlocksFurtherTransitions()
    {
        ReturnRequest request = CreateValidReturnRequest();
        Guid vendorMemberId = Guid.CreateVersion7();
        request.ClearDomainEvents();

        Result blankReason = request.Reject(vendorMemberId, "   ", _clock);
        Assert.True(blankReason.IsFailure);
        Assert.Equal(ReturnErrors.RejectionReasonRequired, blankReason.Error);

        Result rejected = request.Reject(vendorMemberId, "  Item seal broken by buyer  ", _clock);
        Assert.True(rejected.IsSuccess);
        Assert.Equal(ReturnStatus.Rejected, request.Status);
        Assert.Equal("Item seal broken by buyer", request.RejectionReason);
        Assert.Equal(vendorMemberId, request.RejectedByUserId);
        Assert.NotNull(request.RejectedAt);
        Assert.Single(request.DomainEvents, e => e is ReturnRejectedDomainEvent);

        request.ClearDomainEvents();
        Assert.Equal(ErrorType.Conflict, request.Approve(vendorMemberId, _clock).Error.Type);
        Assert.Equal(ErrorType.Conflict, request.Reject(vendorMemberId, "Again", _clock).Error.Type);
        Assert.Equal(ErrorType.Conflict, request.Complete(vendorMemberId, request.MaxRefundableAmount, null, _clock).Error.Type);
        Assert.Empty(request.DomainEvents);
    }

    [Fact]
    public void Complete_DirectlyFromRequested_FailsWithConflict()
    {
        ReturnRequest request = CreateValidReturnRequest();
        request.ClearDomainEvents();

        Result result = request.Complete(Guid.CreateVersion7(), request.MaxRefundableAmount, null, _clock);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Conflict, result.Error.Type);
        Assert.Equal(ReturnStatus.Requested, request.Status);
        Assert.Empty(request.DomainEvents);
    }

    [Fact]
    public void Complete_ValidatesRefundBoundsCurrencyAndResolutionNote()
    {
        ReturnRequest request = CreateValidReturnRequest(maxMinorUnits: 15_000);
        Guid vendorId = Guid.CreateVersion7();
        Assert.True(request.Approve(vendorId, _clock).IsSuccess);
        request.ClearDomainEvents();

        Assert.Equal(
            ReturnErrors.InvalidRefundAmount,
            request.Complete(vendorId, Money.Zero(Currency.Egp), null, _clock).Error);

        Assert.Equal(
            ReturnErrors.RefundExceedsOrderTotal,
            request.Complete(vendorId, Money.FromMinorUnits(15_001, Currency.Egp).Value, null, _clock).Error);

        Assert.Equal(
            ReturnErrors.CurrencyMismatch,
            request.Complete(vendorId, Money.FromMinorUnits(10_000, Currency.Sar).Value, null, _clock).Error);

        Assert.Equal(
            ReturnErrors.ResolutionNoteTooLong,
            request.Complete(vendorId, Money.FromMinorUnits(10_000, Currency.Egp).Value, new string('x', 501), _clock).Error);

        Assert.Equal(ReturnStatus.Approved, request.Status);
        Assert.Empty(request.DomainEvents);
    }

    [Fact]
    public void Create_EnforcesValidationInvariants()
    {
        SubOrderId subOrderId = SubOrderId.New(_clock);
        OrderGroupId orderGroupId = OrderGroupId.New(_clock);
        Guid buyerId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Money validAmount = Money.FromMinorUnits(10_000, Currency.Egp).Value;

        Assert.Equal(
            ReturnErrors.InvalidBuyerId,
            ReturnRequest.Create(subOrderId, orderGroupId, Guid.Empty, storeId, ReturnReason.Other, null, null, validAmount, _clock).Error);

        Assert.Equal(
            ReturnErrors.InvalidStoreId,
            ReturnRequest.Create(subOrderId, orderGroupId, buyerId, Guid.Empty, ReturnReason.Other, null, null, validAmount, _clock).Error);

        Assert.Equal(
            ReturnErrors.InvalidMaxRefundableAmount,
            ReturnRequest.Create(subOrderId, orderGroupId, buyerId, storeId, ReturnReason.Other, null, null, Money.Zero(Currency.Egp), _clock).Error);

        Assert.Equal(
            ReturnErrors.DetailsTooLong,
            ReturnRequest.Create(subOrderId, orderGroupId, buyerId, storeId, ReturnReason.Other, new string('a', 1001), null, validAmount, _clock).Error);

        string[] sixPhotos = Enumerable.Range(1, 6).Select(i => $"https://cdn.orbit.test/p{i}.jpg").ToArray();
        Assert.Equal(
            ReturnErrors.TooManyPhotos,
            ReturnRequest.Create(subOrderId, orderGroupId, buyerId, storeId, ReturnReason.Other, null, sixPhotos, validAmount, _clock).Error);

        Assert.Equal(
            ReturnErrors.InvalidPhotoUrl,
            ReturnRequest.Create(subOrderId, orderGroupId, buyerId, storeId, ReturnReason.Other, null, ["javascript:alert(1)"], validAmount, _clock).Error);
    }

    private ReturnRequest CreateValidReturnRequest(long maxMinorUnits = 25_000) =>
        ReturnRequest.Create(
            SubOrderId.New(_clock),
            OrderGroupId.New(_clock),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            ReturnReason.Defective,
            "Faulty item",
            null,
            Money.FromMinorUnits(maxMinorUnits, Currency.Egp).Value,
            _clock).Value;
}
