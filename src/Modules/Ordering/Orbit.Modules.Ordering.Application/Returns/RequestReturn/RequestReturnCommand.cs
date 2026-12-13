using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Ordering.Domain.Returns;

namespace Orbit.Modules.Ordering.Application.Returns.RequestReturn;

internal sealed record RequestReturnCommand(
    Guid SubOrderId,
    Guid ActorUserId,
    bool IsAdmin,
    string Reason,
    string? Details,
    IReadOnlyList<string>? PhotoUrls) : ICommand<ReturnRequestResponse>;

internal sealed class RequestReturnCommandValidator : AbstractValidator<RequestReturnCommand>
{
    public RequestReturnCommandValidator()
    {
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Reason)
            .NotEmpty()
            .Must(static reason => Enum.TryParse<ReturnReason>(reason, ignoreCase: true, out _))
            .WithMessage("Return reason must be one of: Defective, DamagedInTransit, WrongItem, NotAsDescribed, ChangedMind, Other.");
        RuleFor(x => x.Details)
            .MaximumLength(ReturnRequest.MaxDetailsLength)
            .When(static x => x.Details is not null);
        RuleFor(x => x.PhotoUrls)
            .Must(static photos => photos is null || photos.Count <= ReturnRequest.MaxPhotoCount)
            .WithMessage($"At most {ReturnRequest.MaxPhotoCount} return photos are allowed.");
    }
}

internal sealed class RequestReturnCommandHandler(
    ISubOrderRepository subOrderRepository,
    IReturnRequestRepository returnRequestRepository,
    TimeProvider timeProvider,
    ILogger<RequestReturnCommandHandler> logger)
    : ICommandHandler<RequestReturnCommand, ReturnRequestResponse>
{
    public async Task<Result<ReturnRequestResponse>> HandleAsync(
        RequestReturnCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReturnTelemetry.ActivitySource.StartActivity("ordering.returns.request");
        activity?.SetTag("orbit.ordering.sub_order_id", request.SubOrderId);

        SubOrder? subOrder = await subOrderRepository
            .GetByIdAsync(SubOrderId.From(request.SubOrderId), cancellationToken)
            .ConfigureAwait(false);
        if (subOrder is null)
        {
            return Result.Failure<ReturnRequestResponse>(OrderUseCaseErrors.SubOrderNotFound);
        }

        activity?.SetTag("orbit.ordering.order_group_id", subOrder.OrderGroupId.Value);
        activity?.SetTag("orbit.ordering.store_id", subOrder.StoreId);

        if (subOrder.BuyerId != request.ActorUserId && !request.IsAdmin)
        {
            ReturnTelemetry.ReturnActionDenied(logger, "request", Guid.Empty, subOrder.Id.Value, request.ActorUserId);
            return Result.Failure<ReturnRequestResponse>(ReturnUseCaseErrors.ReturnRequestDenied);
        }

        if (subOrder.Status == SubOrderStatus.Completed && subOrder.ReturnWindowClosesAt is not null)
        {
            RecordTransition("request", "window_closed");
            return Result.Failure<ReturnRequestResponse>(
                ReturnErrors.ReturnWindowClosed(subOrder.ReturnWindowClosesAt.Value, subOrder.ReturnWindowDays));
        }

        if (subOrder.Status == SubOrderStatus.Delivered
            && subOrder.ReturnWindowClosesAt is not null
            && timeProvider.GetUtcNow() > subOrder.ReturnWindowClosesAt.Value)
        {
            RecordTransition("request", "window_closed");
            return Result.Failure<ReturnRequestResponse>(
                ReturnErrors.ReturnWindowClosed(subOrder.ReturnWindowClosesAt.Value, subOrder.ReturnWindowDays));
        }

        ReturnRequest? existingActive = await returnRequestRepository
            .GetActiveBySubOrderIdAsync(subOrder.Id, cancellationToken)
            .ConfigureAwait(false);
        if (existingActive is not null)
        {
            RecordTransition("request", "conflict");
            return Result.Failure<ReturnRequestResponse>(ReturnErrors.ActiveReturnAlreadyExists);
        }

        if (subOrder.Status != SubOrderStatus.Delivered)
        {
            RecordTransition("request", "rejected");
            return Result.Failure<ReturnRequestResponse>(
                SubOrderErrors.InvalidTransition(subOrder.Status, SubOrderStatus.ReturnRequested));
        }

        ReturnReason parsedReason = Enum.Parse<ReturnReason>(request.Reason, ignoreCase: true);
        Result<ReturnRequest> created = ReturnRequest.Create(
            subOrder.Id,
            subOrder.OrderGroupId,
            subOrder.BuyerId,
            subOrder.StoreId,
            parsedReason,
            request.Details,
            request.PhotoUrls,
            subOrder.Total,
            timeProvider);
        if (created.IsFailure)
        {
            RecordTransition("request", "validation_failed");
            return Result.Failure<ReturnRequestResponse>(created.Error);
        }

        Result subOrderResult = subOrder.RequestReturn(timeProvider);
        if (subOrderResult.IsFailure)
        {
            if (subOrderResult.Error == SubOrderErrors.ReturnWindowClosed && subOrder.ReturnWindowClosesAt is not null)
            {
                RecordTransition("request", "window_closed");
                return Result.Failure<ReturnRequestResponse>(
                    ReturnErrors.ReturnWindowClosed(subOrder.ReturnWindowClosesAt.Value, subOrder.ReturnWindowDays));
            }

            RecordTransition("request", "rejected");
            return Result.Failure<ReturnRequestResponse>(subOrderResult.Error);
        }

        await returnRequestRepository.AddAsync(created.Value, cancellationToken).ConfigureAwait(false);

        activity?.SetTag("orbit.ordering.return_request_id", created.Value.Id.Value);
        RecordTransition("request", "succeeded");
        ReturnTelemetry.ReturnRequested(
            logger,
            created.Value.Id.Value,
            subOrder.Id.Value,
            subOrder.StoreId,
            request.ActorUserId,
            parsedReason);

        return Result.Success(ReturnRequestResponseMapper.From(created.Value));
    }

    private static void RecordTransition(string action, string outcome) =>
        ReturnTelemetry.ReturnTransitionsCounter.Add(
            1,
            new KeyValuePair<string, object?>("action", action),
            new KeyValuePair<string, object?>("outcome", outcome));
}
