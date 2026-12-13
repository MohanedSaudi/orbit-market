using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Domain.Returns;

namespace Orbit.Modules.Ordering.Application.Returns.ApproveReturn;

internal sealed record ApproveReturnCommand(
    Guid ReturnRequestId,
    Guid ActorUserId,
    bool IsAdmin) : ICommand<ReturnRequestResponse>;

internal sealed class ApproveReturnCommandValidator : AbstractValidator<ApproveReturnCommand>
{
    public ApproveReturnCommandValidator()
    {
        RuleFor(x => x.ReturnRequestId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
    }
}

internal sealed class ApproveReturnCommandHandler(
    IReturnRequestRepository returnRequestRepository,
    IVendorsStoreGateway vendorsGateway,
    TimeProvider timeProvider,
    ILogger<ApproveReturnCommandHandler> logger)
    : ICommandHandler<ApproveReturnCommand, ReturnRequestResponse>
{
    public async Task<Result<ReturnRequestResponse>> HandleAsync(
        ApproveReturnCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReturnTelemetry.ActivitySource.StartActivity("ordering.returns.approve");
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
                    "approve",
                    returnRequest.Id.Value,
                    returnRequest.SubOrderId.Value,
                    request.ActorUserId);
                return Result.Failure<ReturnRequestResponse>(ReturnUseCaseErrors.ReturnActionDenied);
            }
        }

        Result approveResult = returnRequest.Approve(request.ActorUserId, timeProvider);
        if (approveResult.IsFailure)
        {
            ReturnTelemetry.ReturnTransitionsCounter.Add(
                1,
                new KeyValuePair<string, object?>("action", "approve"),
                new KeyValuePair<string, object?>("outcome", "rejected"));
            return Result.Failure<ReturnRequestResponse>(approveResult.Error);
        }

        ReturnTelemetry.ReturnTransitionsCounter.Add(
            1,
            new KeyValuePair<string, object?>("action", "approve"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));
        ReturnTelemetry.ReturnApproved(
            logger,
            returnRequest.Id.Value,
            returnRequest.SubOrderId.Value,
            returnRequest.StoreId,
            request.ActorUserId);

        return Result.Success(ReturnRequestResponseMapper.From(returnRequest));
    }
}
