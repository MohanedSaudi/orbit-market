using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Contracts;
using Orbit.Modules.Fulfillment.Contracts.Dtos;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;

namespace Orbit.Modules.Ordering.Application.Returns.CompleteReturn;

internal sealed record CompleteReturnCommand(
    Guid ReturnRequestId,
    Guid ActorUserId,
    bool IsAdmin,
    string? ResolutionNote) : ICommand<ReturnRequestResponse>;

internal sealed class CompleteReturnCommandValidator : AbstractValidator<CompleteReturnCommand>
{
    public CompleteReturnCommandValidator()
    {
        RuleFor(x => x.ReturnRequestId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.ResolutionNote)
            .MaximumLength(ReturnRequest.MaxReasonLength)
            .When(static x => x.ResolutionNote is not null);
    }
}

internal sealed class CompleteReturnCommandHandler(
    IReturnRequestRepository returnRequestRepository,
    ISubOrderRepository subOrderRepository,
    IVendorsStoreGateway vendorsGateway,
    IFulfillmentApi fulfillmentApi,
    TimeProvider timeProvider,
    ILogger<CompleteReturnCommandHandler> logger)
    : ICommandHandler<CompleteReturnCommand, ReturnRequestResponse>
{
    public async Task<Result<ReturnRequestResponse>> HandleAsync(
        CompleteReturnCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReturnTelemetry.ActivitySource.StartActivity("ordering.returns.complete");
        activity?.SetTag("orbit.ordering.return_request_id", request.ReturnRequestId);

        ReturnRequest? returnRequest = await returnRequestRepository
            .GetByIdAsync(ReturnRequestId.From(request.ReturnRequestId), cancellationToken)
            .ConfigureAwait(false);
        if (returnRequest is null)
        {
            return Result.Failure<ReturnRequestResponse>(ReturnUseCaseErrors.ReturnNotFound);
        }

        activity?.SetTag("orbit.ordering.sub_order_id", returnRequest.SubOrderId.Value);
        activity?.SetTag("orbit.ordering.store_id", returnRequest.StoreId);

        if (!request.IsAdmin)
        {
            Result<bool> membership = await vendorsGateway
                .IsStoreMemberAsync(returnRequest.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (membership.IsFailure)
            {
                return Result.Failure<ReturnRequestResponse>(membership.Error);
            }

            if (!membership.Value)
            {
                ReturnTelemetry.ReturnActionDenied(
                    logger,
                    "complete",
                    returnRequest.Id.Value,
                    returnRequest.SubOrderId.Value,
                    request.ActorUserId);
                return Result.Failure<ReturnRequestResponse>(ReturnUseCaseErrors.ReturnActionDenied);
            }
        }

        SubOrder? subOrder = await subOrderRepository
            .GetByIdAsync(returnRequest.SubOrderId, cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            return Result.Failure<ReturnRequestResponse>(OrderUseCaseErrors.SubOrderNotFound);
        }

        if (returnRequest.Status == ReturnStatus.Approved)
        {
            ShipmentDto? returnShipment = await fulfillmentApi
                .GetReturnShipmentBySubOrderIdAsync(returnRequest.SubOrderId.Value, cancellationToken)
                .ConfigureAwait(false);
            if (returnShipment is null || !string.Equals(returnShipment.Status, "ReturnReceived", StringComparison.Ordinal))
            {
                ReturnTelemetry.ReturnTransitionsCounter.Add(
                    1,
                    new KeyValuePair<string, object?>("action", "complete"),
                    new KeyValuePair<string, object?>("outcome", "rejected"));
                return Result.Failure<ReturnRequestResponse>(ReturnUseCaseErrors.ReturnNotReceived);
            }
        }

        Money refundAmount = returnRequest.MaxRefundableAmount;

        Result completeResult = returnRequest.Complete(
            request.ActorUserId,
            refundAmount,
            request.ResolutionNote,
            timeProvider);
        if (completeResult.IsFailure)
        {
            ReturnTelemetry.ReturnTransitionsCounter.Add(
                1,
                new KeyValuePair<string, object?>("action", "complete"),
                new KeyValuePair<string, object?>("outcome", "rejected"));
            return Result.Failure<ReturnRequestResponse>(completeResult.Error);
        }

        Result subOrderReturned = subOrder.MarkReturned(timeProvider);
        if (subOrderReturned.IsFailure)
        {
            ReturnTelemetry.ReturnTransitionsCounter.Add(
                1,
                new KeyValuePair<string, object?>("action", "complete"),
                new KeyValuePair<string, object?>("outcome", "rejected"));
            return Result.Failure<ReturnRequestResponse>(subOrderReturned.Error);
        }

        ReturnTelemetry.ReturnTransitionsCounter.Add(
            1,
            new KeyValuePair<string, object?>("action", "complete"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));
        ReturnTelemetry.ReturnCompleted(
            logger,
            returnRequest.Id.Value,
            subOrder.Id.Value,
            returnRequest.StoreId,
            request.ActorUserId,
            refundAmount.MinorUnits,
            refundAmount.Currency.Code);

        return Result.Success(ReturnRequestResponseMapper.From(returnRequest));
    }
}
