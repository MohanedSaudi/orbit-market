using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;

namespace Orbit.Modules.Ordering.Application.Returns.RejectReturn;

internal sealed record RejectReturnCommand(
    Guid ReturnRequestId,
    Guid ActorUserId,
    bool IsAdmin,
    string RejectionReason) : ICommand<ReturnRequestResponse>;

internal sealed class RejectReturnCommandValidator : AbstractValidator<RejectReturnCommand>
{
    public RejectReturnCommandValidator()
    {
        RuleFor(x => x.ReturnRequestId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.RejectionReason)
            .NotEmpty()
            .Must(static reason => !string.IsNullOrWhiteSpace(reason))
            .WithMessage("Rejection reason is required.")
            .MaximumLength(ReturnRequest.MaxReasonLength);
    }
}

internal sealed class RejectReturnCommandHandler(
    IReturnRequestRepository returnRequestRepository,
    ISubOrderRepository subOrderRepository,
    IVendorsStoreGateway vendorsGateway,
    TimeProvider timeProvider,
    ILogger<RejectReturnCommandHandler> logger)
    : ICommandHandler<RejectReturnCommand, ReturnRequestResponse>
{
    public async Task<Result<ReturnRequestResponse>> HandleAsync(
        RejectReturnCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReturnTelemetry.ActivitySource.StartActivity("ordering.returns.reject");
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
                    "reject",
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

        Result rejectResult = returnRequest.Reject(request.ActorUserId, request.RejectionReason, timeProvider);
        if (rejectResult.IsFailure)
        {
            ReturnTelemetry.ReturnTransitionsCounter.Add(
                1,
                new KeyValuePair<string, object?>("action", "reject"),
                new KeyValuePair<string, object?>("outcome", "rejected"));
            return Result.Failure<ReturnRequestResponse>(rejectResult.Error);
        }

        Result subOrderRevert = subOrder.RejectReturn(timeProvider);
        if (subOrderRevert.IsFailure)
        {
            ReturnTelemetry.ReturnTransitionsCounter.Add(
                1,
                new KeyValuePair<string, object?>("action", "reject"),
                new KeyValuePair<string, object?>("outcome", "rejected"));
            return Result.Failure<ReturnRequestResponse>(subOrderRevert.Error);
        }

        ReturnTelemetry.ReturnTransitionsCounter.Add(
            1,
            new KeyValuePair<string, object?>("action", "reject"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));
        ReturnTelemetry.ReturnRejected(
            logger,
            returnRequest.Id.Value,
            subOrder.Id.Value,
            returnRequest.StoreId,
            request.ActorUserId);

        return Result.Success(ReturnRequestResponseMapper.From(returnRequest));
    }
}
